using System.Net;
using System.Text;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Site.Infrastructure.Http;
using soft.square.net.WebApi.Modules.Site.UseCases;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;

namespace soft.square.net.WebApi.Modules.Site.IntegrationTests.Http;

public sealed class ContentSiteSourceTests
{
    private readonly FakeGateway _gateway = new();
    private readonly SiteOptions _options = new() { ApiBaseUrl = "http://gateway.test/" };
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ContentSiteSource Source() =>
        new(new SiteHttpClient(_gateway, TimeSpan.FromSeconds(5)), new TestTenant("acme"), new Monitor(_options));

    // Content's answer, with the fields the site does not read.
    private const string PostJson = """
        {"id":7,"publicId":"p1","permalink":"/api/content/public/p1","postKind":"post.news","pressId":"x","categoryId":"c",
         "title":"مرحبا","publishedAt":"2026-11-28T10:00:00+00:00","schemaId":"post.news","schemaVersion":1,
         "document":{"schemaId":"post.news","content":{"headline":"مرحبا"},"children":[]},
         "languages":["ar"],"servedLanguages":["ar"],"urlPrefix":"news/local","canonicalPath":"/news/local/مرحبا","body":""}
        """;

    [Fact]
    public async Task AnAddressIsAskedAsItsPrefixAndSlugAnonymouslyForTheTenant()
    {
        _gateway.Answer(HttpStatusCode.OK, $$"""{"status":"found","publicId":"p1","location":null,"post":{{PostJson}}}""");

        var answer = await Source().ResolveAsync("/news/local/مرحبا", "ar-EG", Ct);

        var request = _gateway.Requests.ShouldHaveSingleItem();
        request.RequestUri!.AbsoluteUri.ShouldBe(
            $"http://gateway.test/api/content/public/resolve?prefix=news%2Flocal&slug={Uri.EscapeDataString("مرحبا")}&culture=ar-EG");
        request.Headers.GetValues("X-Tenant").ShouldBe(["acme"]);
        request.Headers.Authorization.ShouldBeNull();
        request.Headers.Contains("Cookie").ShouldBeFalse();
        answer.Status.ShouldBe(SiteAddressStatus.Found);
        answer.Post!.Language.ShouldBe("ar");
        answer.Post.CanonicalPath.ShouldBe("/news/local/مرحبا");
        answer.Post.UrlPrefix.ShouldBe("news/local");
        answer.Post.Document.GetProperty("content").GetProperty("headline").GetString().ShouldBe("مرحبا");
    }

    [Theory]
    [InlineData("""{"status":"moved","publicId":"p1","location":"/news/new"}""", SiteAddressStatus.Moved, "/news/new")]
    [InlineData("""{"status":"gone","publicId":"p1"}""", SiteAddressStatus.Gone, null)]
    public async Task MovedAndGoneAreRead(string json, SiteAddressStatus status, string? location)
    {
        _gateway.Answer(HttpStatusCode.OK, json);

        var answer = await Source().ResolveAsync("/news/old", null, Ct);

        answer.Status.ShouldBe(status);
        answer.Location.ShouldBe(location);
    }

    [Fact]
    public async Task TheApisOwnNotFoundIsAnAnswer()
    {
        _gateway.Answer(HttpStatusCode.NotFound, """{"title":"Not found","status":404}""", "application/problem+json");

        (await Source().ResolveAsync("/news/x", null, Ct)).Status.ShouldBe(SiteAddressStatus.NotFound);
        (await Source().GetPostAsync("p1", null, Ct)).ShouldBeNull();
    }

    [Fact]
    public async Task ANotFoundWithoutAProblemMeansContentIsNotThere()
    {
        _gateway.Answer(HttpStatusCode.NotFound, "", null);

        await Should.ThrowAsync<SiteSourceException>(() => Source().ResolveAsync("/news/x", null, Ct));
        await Should.ThrowAsync<SiteSourceException>(() => Source().GetPostAsync("p1", null, Ct));
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Redirect)]
    public async Task AnyOtherAnswerIsAFailureNotAnAbsence(HttpStatusCode status)
    {
        _gateway.Answer(status, """{"title":"x"}""", "application/problem+json");

        await Should.ThrowAsync<SiteSourceException>(() => Source().ResolveAsync("/news/x", null, Ct));
        await Should.ThrowAsync<SiteSourceException>(() => Source().GetPostAsync("p1", null, Ct));
        await Should.ThrowAsync<SiteSourceException>(() => Source().GetViewAsync("p1", "en", SiteView.Page, Ct));
        await Should.ThrowAsync<SiteSourceException>(() => Source().ListPublishedAsync(1, 500, Ct));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("""{"status":"found","publicId":"p1"}""")]
    [InlineData("""{"status":"other","publicId":"p1"}""")]
    [InlineData("""{"status":"gone"}""")]
    public async Task AnUnexpectedBodyIsAFailure(string json)
    {
        _gateway.Answer(HttpStatusCode.OK, json);

        await Should.ThrowAsync<SiteSourceException>(() => Source().ResolveAsync("/news/x", null, Ct));
    }

    [Theory]
    [InlineData(SiteView.Page, "http://gateway.test/api/contentdesigner/render/p1?culture=ar")]
    [InlineData(SiteView.Amp, "http://gateway.test/api/contentdesigner/render/p1/amp?culture=ar")]
    public async Task AViewComesFromTheRenderer(SiteView view, string url)
    {
        _gateway.Answer(HttpStatusCode.OK, "<!doctype html>x", "text/html");

        (await Source().GetViewAsync("p1", "ar", view, Ct)).ShouldBe("<!doctype html>x");
        _gateway.Requests.ShouldHaveSingleItem().RequestUri!.AbsoluteUri.ShouldBe(url);
    }

    [Theory]
    [InlineData("application/problem+json")] // no published design
    [InlineData(null)] // no ContentDesigner
    public async Task TheRenderersNotFoundMeansNoDesign(string? contentType)
    {
        _gateway.Answer(HttpStatusCode.NotFound, "", contentType);

        (await Source().GetViewAsync("p1", "en", SiteView.Page, Ct)).ShouldBeNull();
    }

    [Theory]
    [InlineData("<!doctype html>", "application/json")]
    [InlineData("", "text/html")]
    public async Task ARendererAnswerThatIsNotAPageIsAFailure(string body, string contentType)
    {
        _gateway.Answer(HttpStatusCode.OK, body, contentType);

        await Should.ThrowAsync<SiteSourceException>(() => Source().GetViewAsync("p1", "en", SiteView.Page, Ct));
    }

    [Fact]
    public async Task ThePublishedListIsReadAPageAtATime()
    {
        _gateway.Answer(HttpStatusCode.OK, """
            {"page":2,"pageSize":500,"total":501,"items":[{"publicId":"p1","title":"T","addresses":[{"culture":"en","path":"/news/t"},{"path":"/news/p1"}],"updatedAt":"2026-11-28T10:00:00Z"}]}
            """);

        var page = await Source().ListPublishedAsync(2, 500, Ct);

        _gateway.Requests.ShouldHaveSingleItem().RequestUri!.PathAndQuery.ShouldBe("/api/content/public?page=2&pageSize=500");
        page.Total.ShouldBe(501);
        page.Items.ShouldHaveSingleItem().Addresses.ShouldBe([new SiteLink("en", "/news/t"), new SiteLink(null, "/news/p1")]);
    }

    [Theory]
    [InlineData("..")]
    [InlineData("a/b")]
    [InlineData("a?x=1")]
    [InlineData("")]
    public async Task AStrangePublicIdNeverReachesAnApi(string publicId)
    {
        (await Source().GetPostAsync(publicId, null, Ct)).ShouldBeNull();
        (await Source().GetViewAsync(publicId, "en", SiteView.Page, Ct)).ShouldBeNull();
        _gateway.Requests.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData("gateway")]
    [InlineData("file:///etc/")]
    public async Task WithoutTheGatewaysAddressNothingIsAsked(string baseUrl)
    {
        _options.ApiBaseUrl = baseUrl;

        var failure = await Should.ThrowAsync<SiteSourceException>(() => Source().ResolveAsync("/news/x", null, Ct));

        failure.Message.ShouldContain("Site:ApiBaseUrl");
        _gateway.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task AnUnreachableOrSlowGatewayIsAFailure()
    {
        _gateway.Failure = new HttpRequestException("refused");
        await Should.ThrowAsync<SiteSourceException>(() => Source().ResolveAsync("/news/x", null, Ct));

        _gateway.Failure = new TaskCanceledException("timeout");
        await Should.ThrowAsync<SiteSourceException>(() => Source().GetViewAsync("p1", "en", SiteView.Page, Ct));
    }

    private sealed class FakeGateway : HttpMessageHandler
    {
        private (HttpStatusCode Status, string Body, string? ContentType) _answer = (HttpStatusCode.OK, "{}", "application/json");

        public List<HttpRequestMessage> Requests { get; } = [];
        public Exception? Failure { get; set; }

        public void Answer(HttpStatusCode status, string body, string? contentType = "application/json") =>
            _answer = (status, body, contentType);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request);
            if (Failure is not null) throw Failure;
            var content = new ByteArrayContent(Encoding.UTF8.GetBytes(_answer.Body));
            if (_answer.ContentType is not null) content.Headers.TryAddWithoutValidation("Content-Type", _answer.ContentType + "; charset=utf-8");
            return Task.FromResult(new HttpResponseMessage(_answer.Status) { Content = content, RequestMessage = request });
        }
    }

    private sealed class TestTenant(string id) : ITenantContext
    {
        public TenantInfo? Tenant { get; } = new(id, id, TenantStatus.Active, [], "", "");
        public string? ResolvedBy => "test";
    }

    private sealed class Monitor(SiteOptions value) : IOptionsMonitor<SiteOptions>
    {
        public SiteOptions CurrentValue => value;
        public SiteOptions Get(string? name) => value;
        public IDisposable? OnChange(Action<SiteOptions, string?> listener) => null;
    }
}
