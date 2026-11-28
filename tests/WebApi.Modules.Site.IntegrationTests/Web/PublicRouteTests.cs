using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Site.Infrastructure.Data;
using soft.square.net.WebApi.Modules.Site.Infrastructure.Http;
using soft.square.net.WebApi.Modules.Site.IntegrationTests.Data;
using soft.square.net.WebApi.Modules.Site.UseCases;
using soft.square.net.WebApi.Modules.Site.UseCases.Caching;
using soft.square.net.WebApi.Modules.Site.UseCases.Events;
using soft.square.net.WebApi.Modules.Site.UseCases.Pages;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;
using soft.square.net.WebApi.Modules.Site.Web;

namespace soft.square.net.WebApi.Modules.Site.IntegrationTests.Web;

/// <summary>
/// The module's route over real HTTP, with everything behind it (cache, pages, the Content source, the SQLite state)
/// and a fake gateway for Content and ContentDesigner.
/// </summary>
public sealed class PublicRouteTests : IAsyncLifetime
{
    private readonly SiteDatabase _database = new();
    private readonly Gateway _gateway = new();
    private WebApplication _app = null!;
    private HttpClient _client = null!;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        var services = builder.Services;
        services.Configure<SiteOptions>(o => o.ApiBaseUrl = "http://gateway.test");
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<ITenantContext>(_ => new TestTenant());
        services.AddScoped(_ => _database.For("acme"));
        services.AddScoped<SiteState>();
        services.AddScoped<ISiteState>(sp => sp.GetRequiredService<SiteState>());
        services.AddScoped<ICacheStamps>(sp => sp.GetRequiredService<SiteState>());
        services.AddSingleton(new SiteHttpClient(_gateway, TimeSpan.FromSeconds(5)));
        services.AddScoped<ContentSiteSource>();
        services.AddScoped<ISiteSource>(sp => ActivatorUtilities.CreateInstance<CachingSiteSource>(sp, sp.GetRequiredService<ContentSiteSource>()));
        services.AddSingleton<SiteCache>();
        services.AddSingleton<RichTextSanitizer>();
        services.AddSingleton<DefaultTemplate>();
        services.AddScoped<SitePages>();
        _app = builder.Build();
        new SiteRoutes().AddRoutes(_app.MapGroup("/api/site"));
        await _app.StartAsync(Ct);
        _client = _app.GetTestClient();
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _app.DisposeAsync();
        _database.Dispose();
    }

    private Task<HttpResponseMessage> Get(string path, params (string Name, string Value)[] headers) => Send(HttpMethod.Get, path, headers);

    private async Task<HttpResponseMessage> Send(HttpMethod method, string path, params (string Name, string Value)[] headers)
    {
        var request = new HttpRequestMessage(method, "/api/site/web" + path);
        foreach (var (name, value) in headers) request.Headers.TryAddWithoutValidation(name, value);
        return await _client.SendAsync(request, Ct);
    }

    [Fact]
    public async Task APageHasItsHeadersAndIsRevalidatedWithItsETag()
    {
        var first = await Get("/news/local/" + Uri.EscapeDataString("مرحبا"));

        first.StatusCode.ShouldBe(HttpStatusCode.OK);
        first.Content.Headers.ContentType!.ToString().ShouldBe("text/html; charset=utf-8");
        first.Headers.CacheControl!.ToString().ShouldBe("public, must-revalidate, max-age=0");
        first.Headers.GetValues("X-Content-Type-Options").ShouldBe(["nosniff"]);
        first.Headers.GetValues("Content-Security-Policy").ShouldBe([DefaultTemplate.PageCsp]);
        (await first.Content.ReadAsStringAsync(Ct)).ShouldContain("dir=\"rtl\"");
        _gateway.Paths[0].ShouldStartWith("/api/content/public/resolve?prefix=news%2Flocal&slug=%D9%85");

        var again = await Get("/news/local/" + Uri.EscapeDataString("مرحبا"), ("If-None-Match", first.Headers.ETag!.Tag));
        again.StatusCode.ShouldBe(HttpStatusCode.NotModified);
        (await again.Content.ReadAsByteArrayAsync(Ct)).ShouldBeEmpty();
    }

    [Fact]
    public async Task HeadHasTheHeadersWithoutTheBody()
    {
        var head = await Send(HttpMethod.Head, "/robots.txt");

        head.StatusCode.ShouldBe(HttpStatusCode.OK);
        head.Content.Headers.ContentLength!.Value.ShouldBeGreaterThan(0);
        (await head.Content.ReadAsByteArrayAsync(Ct)).ShouldBeEmpty();
    }

    [Fact]
    public async Task ARedirectCarriesItsLocationAndIsNotKept()
    {
        var moved = await Get("/news/old?lang=ar");

        moved.StatusCode.ShouldBe(HttpStatusCode.MovedPermanently);
        moved.Headers.Location!.OriginalString.ShouldBe($"/news/local/{Uri.EscapeDataString("مرحبا")}?lang=ar");
        moved.Headers.CacheControl!.NoCache.ShouldBeTrue();
    }

    [Fact]
    public async Task AFailureIsA503ThatNothingKeeps()
    {
        var failed = await Get("/news/broken");

        failed.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        failed.Headers.CacheControl!.NoStore.ShouldBeTrue();
        failed.Headers.RetryAfter!.Delta.ShouldBe(TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task TheRootAndUnknownAddressesAreNotFoundPages()
    {
        foreach (var path in new[] { "", "/", "/nothing", "/news/..%2F..%2Fadmin" })
        {
            var response = await Get(path);
            response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        }
    }

    [Fact]
    public async Task TheRouteIsAnonymousAndAnswersOnlyReads()
    {
        var endpoint = ((IEndpointRouteBuilder)_app).DataSources.SelectMany(s => s.Endpoints).ShouldHaveSingleItem();
        endpoint.Metadata.GetMetadata<Microsoft.AspNetCore.Authorization.IAllowAnonymous>().ShouldNotBeNull();
        endpoint.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods.ShouldBe(["GET", "HEAD"]);
        (await Send(HttpMethod.Post, "/news/x")).StatusCode.ShouldBe(HttpStatusCode.MethodNotAllowed);
    }

    [Theory]
    [InlineData("", "news.example", null, "news.example", "https://news.example")]
    [InlineData("", "NEWS.example:8443", "http", "news.example", "http://news.example:8443")]
    [InlineData("", "evil.example", "https", "news.example", "https://news.example")]
    [InlineData("", "gateway:5080", null, null, null)]
    [InlineData("https://{tenant}.sites.example/", "evil.example", null, null, "https://acme.sites.example")]
    [InlineData("javascript:alert(1)", "news.example", null, "news.example", null)]
    public void TheSitemapsAddressNeverTakesAnUnknownHost(string setting, string forwardedHost, string? proto, string? tenantHost, string? expected)
    {
        var request = new DefaultHttpContext().Request;
        request.Scheme = "https";
        request.Headers["X-Forwarded-Host"] = forwardedHost;
        if (proto is not null) request.Headers["X-Forwarded-Proto"] = proto;
        var tenant = new TenantInfo("acme", "Acme", TenantStatus.Active, tenantHost is null ? [] : [tenantHost], "", "");

        SiteBaseUrl.Of(setting, tenant, request).ShouldBe(expected);
    }

    private sealed class TestTenant : ITenantContext
    {
        public TenantInfo? Tenant { get; } = new("acme", "Acme", TenantStatus.Active, ["news.example"], "", "");
        public string? ResolvedBy => "host";
    }

    private sealed class Gateway : HttpMessageHandler
    {
        public List<string> Paths { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.PathAndQuery;
            lock (Paths) Paths.Add(path);
            if (path.Contains("slug=broken")) return Respond(HttpStatusCode.InternalServerError, "{}", "application/json");
            if (path.Contains("slug=old")) return Respond(HttpStatusCode.OK, """{"status":"moved","publicId":"p1","location":"/news/local/مرحبا"}""", "application/json");
            if (path.Contains("slug=%D9%85")) return Respond(HttpStatusCode.OK, """
                {"status":"found","publicId":"p1","post":{"publicId":"p1","title":"مرحبا","publishedAt":"2026-11-28T10:00:00Z",
                 "document":{"schemaId":"post.news","content":{},"children":[]},"urlPrefix":"news/local","canonicalPath":"/news/local/مرحبا"}}
                """, "application/json");
            if (path.StartsWith("/api/content/public/resolve")) return Respond(HttpStatusCode.NotFound, """{"status":404}""", "application/problem+json");
            return Respond(HttpStatusCode.NotFound, "", "text/plain");
        }

        private static Task<HttpResponseMessage> Respond(HttpStatusCode status, string body, string type) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, System.Text.Encoding.UTF8, type) });
    }
}
