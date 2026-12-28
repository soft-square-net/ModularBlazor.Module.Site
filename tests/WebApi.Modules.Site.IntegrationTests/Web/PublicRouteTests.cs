using System.Net;
using System.Text;
using soft.square.net.WebApi.Contracts.Messaging;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Site.Infrastructure.Data;
using soft.square.net.WebApi.Modules.Site.Infrastructure.Http;
using soft.square.net.WebApi.Modules.Site.IntegrationTests.Data;
using soft.square.net.WebApi.Modules.Site.UseCases;
using soft.square.net.WebApi.Modules.Site.UseCases.Ads;
using soft.square.net.WebApi.Modules.Site.UseCases.Caching;
using soft.square.net.WebApi.Modules.Site.UseCases.Events;
using soft.square.net.WebApi.Modules.Site.UseCases.Formats;
using soft.square.net.WebApi.Modules.Site.UseCases.Pages;
using soft.square.net.WebApi.Modules.Site.UseCases.Seo;
using soft.square.net.WebApi.Contracts.Indexing;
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
    private readonly Indexing _indexing = new();
    private WebApplication _app = null!;
    private HttpClient _client = null!;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        var services = builder.Services;
        services.Configure<SiteOptions>(o => { o.ApiBaseUrl = "http://gateway.test"; o.Audience.Enabled = true; });
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<ITenantContext>(_ => new TestTenant());
        services.AddScoped(_ => _database.For("acme"));
        services.AddScoped<SiteState>();
        services.AddScoped<ISiteState>(sp => sp.GetRequiredService<SiteState>());
        services.AddScoped<ICacheStamps>(sp => sp.GetRequiredService<SiteState>());
        services.AddSingleton(new SiteHttpClient(_gateway, TimeSpan.FromSeconds(5)));
        services.AddScoped<ContentSiteSource>();
        services.AddScoped<ISitePreviewSource>(sp => sp.GetRequiredService<ContentSiteSource>());
        services.AddScoped<ISiteSource>(sp => ActivatorUtilities.CreateInstance<CachingSiteSource>(sp, sp.GetRequiredService<ContentSiteSource>()));
        services.AddSingleton<SiteCache>();
        services.AddSingleton<RichTextSanitizer>();
        services.AddSingleton<DefaultTemplate>();
        services.AddScoped<ISiteFormats, SiteFormatsReader>();
        services.AddScoped<ISiteSeo, SeoSiteSource>();
        services.AddScoped<soft.square.net.WebApi.Modules.Site.UseCases.Brand.ISiteBrand, soft.square.net.WebApi.Modules.Site.Infrastructure.Files.BrandFolder>();
        services.AddSingleton<SeoMemory>();
        services.AddScoped<SiteSeoReader>();
        services.AddSingleton<IEnvironmentIndexing>(_indexing);
        services.AddScoped<SitePages>();
        services.AddScoped<IAdsSource, AdsSiteSource>();
        services.AddScoped<soft.square.net.WebApi.Modules.Site.UseCases.Audience.IAudienceSource, AudienceSiteSource>();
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

    private const string Secret = "0123456789abcdef0123456789abcdef0123456789abcdef";

    [Fact]
    public async Task APreviewLinkShowsTheWorkingCopy_Uncached_NotIndexed_AndAsksContentOnlyForARealLookingSecret()
    {
        var response = await Get("/preview/" + Secret);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(Ct)).ShouldContain("working copy");
        response.Headers.CacheControl!.NoStore.ShouldBeTrue();
        response.Headers.GetValues("X-Robots-Tag").ShouldContain("noindex, nofollow");
        response.Headers.GetValues("Referrer-Policy").ShouldContain("no-referrer");
        _gateway.Paths.ShouldContain("/api/content/preview/" + Secret);
    }

    [Fact]
    public async Task AnUnknownSecretIs404_AMalformedOneNeverReachesContent()
    {
        (await Get("/preview/" + new string('a', 48))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await Get("/preview/nonsense")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await Get("/preview/" + Secret.ToUpperInvariant())).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        _gateway.Paths.ShouldNotContain("/api/content/preview/nonsense");
        _gateway.Paths.ShouldNotContain("/api/content/preview/" + Secret.ToUpperInvariant());
    }

    [Fact]
    public async Task TheFloorsAreForwardedWithTheCountryHeaderAndKeepTheirCaching()
    {
        var response = await Get("/_ads/floors", ("CF-IPCountry", "SA"), ("Cookie", "secret=1"), ("X-Unrelated", "x"));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(Ct)).ShouldBe("""{"floorProvider":"ads-server"}""");
        response.Headers.CacheControl!.MaxAge.ShouldBe(TimeSpan.FromSeconds(300));
        response.Headers.Vary.ShouldContain("CF-IPCountry");
        var call = _gateway.AdsCalls.ShouldHaveSingleItem();
        call.Headers["CF-IPCountry"].ShouldBe("SA");
        call.Headers["X-Tenant"].ShouldBe("acme");
        call.Headers.ShouldNotContainKey("Cookie");
        call.Headers.ShouldNotContainKey("X-Unrelated");
    }

    [Fact]
    public async Task AnAnalyticsReportIsPostedAsJsonAndALargeOneIsRefused()
    {
        var report = new HttpRequestMessage(HttpMethod.Post, "/api/site/web/_ads/analytics")
        {
            Content = new StringContent("""{"sample":10,"events":[]}""", Encoding.UTF8, "text/plain")
        };
        var sent = await _client.SendAsync(report, Ct);
        sent.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var call = _gateway.AdsCalls.ShouldHaveSingleItem();
        (call.Method, call.Body).ShouldBe(("POST", """{"sample":10,"events":[]}"""));

        var big = new HttpRequestMessage(HttpMethod.Post, "/api/site/web/_ads/analytics") { Content = new StringContent(new string('x', 9000)) };
        (await _client.SendAsync(big, Ct)).StatusCode.ShouldBe(HttpStatusCode.RequestEntityTooLarge);
        _gateway.AdsCalls.Count.ShouldBe(1);
    }

    [Fact]
    public async Task TheAdsServersNoHeaderBiddingAnswerPassesThroughAndOtherPathsAreNotForwarded()
    {
        var off = await Get("/_ads/currency.json");
        off.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await off.Content.ReadAsStringAsync(Ct)).ShouldContain("Header bidding is off");

        var other = await Get("/_ads/settings");
        other.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        _gateway.AdsCalls.Count.ShouldBe(1);
    }

    [Fact]
    public async Task TheHouseDecisionIsPostedWithTheCountryHeaderAndKeepsItsNoStoreCaching()
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/site/web/_ads/house")
        {
            Content = new StringContent("""{"slots":[{"code":"top"}]}""", Encoding.UTF8, "text/plain")
        };
        request.Headers.TryAddWithoutValidation("CF-IPCountry", "EG");
        request.Headers.TryAddWithoutValidation("Cookie", "secret=1");
        var response = await _client.SendAsync(request, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/json");
        (await response.Content.ReadAsStringAsync(Ct)).ShouldBe("""{"slots":{"top":{"outcome":"bid"}}}""");
        response.Headers.CacheControl!.Private.ShouldBeTrue();
        response.Headers.CacheControl.NoStore.ShouldBeTrue();
        response.Headers.Vary.ShouldContain("CF-IPCountry");
        var call = _gateway.AdsCalls.ShouldHaveSingleItem();
        (call.Method, call.Path, call.Body).ShouldBe(("POST", "/api/ads/public/house", """{"slots":[{"code":"top"}]}"""));
        call.Headers["CF-IPCountry"].ShouldBe("EG");
        call.Headers["X-Tenant"].ShouldBe("acme");
        call.Headers.ShouldNotContainKey("Cookie");
    }

    [Fact]
    public async Task AHouseEventIsPostedAndItsNoContentPassesThroughAndALargeOneIsRefused()
    {
        var sent = await _client.SendAsync(new HttpRequestMessage(HttpMethod.Post, "/api/site/web/_ads/house-events")
            { Content = new StringContent("""{"kind":"shown"}""", Encoding.UTF8, "text/plain") }, Ct);
        sent.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var call = _gateway.AdsCalls.ShouldHaveSingleItem();
        (call.Method, call.Path, call.Body).ShouldBe(("POST", "/api/ads/public/house-events", """{"kind":"shown"}"""));

        foreach (var path in new[] { "house", "house-events" })
        {
            var big = new HttpRequestMessage(HttpMethod.Post, "/api/site/web/_ads/" + path) { Content = new StringContent(new string('x', 9000)) };
            (await _client.SendAsync(big, Ct)).StatusCode.ShouldBe(HttpStatusCode.RequestEntityTooLarge);
        }
        _gateway.AdsCalls.Count.ShouldBe(1);
    }

    [Fact]
    public async Task AVideosPlanIsAskedWithItsOwnParametersAndTheCountryAndIsNeverCached()
    {
        var response = await Get("/_ads/plan?section=34&lang=ar&post=p1&duration=90.5&page=https%3A%2F%2Fnews.example%2F%D8%A3&tenant=other&lang=en",
            ("CF-IPCountry", "SA"), ("Cookie", "secret=1"));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(Ct)).ShouldBe("""{"type":"mudtail-ad-plan"}""");
        response.Headers.CacheControl!.ToString().ShouldBe("no-store, private");
        var call = _gateway.AdsCalls.ShouldHaveSingleItem();
        // Its own parameters, each once; nothing else of the reader's query.
        (call.Method, call.Path).ShouldBe(("GET", "/api/ads/public/plan?section=34&lang=ar&post=p1&duration=90.5&page=https%3A%2F%2Fnews.example%2F%D8%A3"));
        call.Headers["CF-IPCountry"].ShouldBe("SA");
        call.Headers["X-Tenant"].ShouldBe("acme");
        call.Headers.ShouldNotContainKey("Cookie");
    }

    [Theory]
    [InlineData("none", HttpStatusCode.NoContent)]
    [InlineData("absent", HttpStatusCode.NotFound)]
    [InlineData("down", HttpStatusCode.ServiceUnavailable)]
    public async Task AVideoWithoutAPlanIsAnsweredAsTheAdsServerSaysAndNotCachedEither(string section, HttpStatusCode status)
    {
        var response = await Get("/_ads/plan?section=" + section);

        response.StatusCode.ShouldBe(status);
        response.Headers.CacheControl!.NoStore.ShouldBeTrue();
        (await response.Content.ReadAsByteArrayAsync(Ct)).ShouldBeEmpty();
    }

    [Fact]
    public async Task TheVideoPlayersReportMayBeLargerThanTheOthers()
    {
        HttpRequestMessage Report(int length) => new(HttpMethod.Post, "/api/site/web/_ads/video-events") { Content = new StringContent(new string('x', length)) };

        (await _client.SendAsync(Report(32 * 1024), Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var call = _gateway.AdsCalls.ShouldHaveSingleItem();
        (call.Method, call.Path, call.Body.Length).ShouldBe(("POST", "/api/ads/public/video-events", 32 * 1024));

        (await _client.SendAsync(Report(32 * 1024 + 1), Ct)).StatusCode.ShouldBe(HttpStatusCode.RequestEntityTooLarge);
        _gateway.AdsCalls.Count.ShouldBe(1);
    }

    [Fact]
    public async Task APictureIsPassedOnAsBytesWithItsTypeAndCaching()
    {
        var response = await Get("/_ads/media/7", ("CF-IPCountry", "SA"), ("Cookie", "secret=1"));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("image/png");
        response.Headers.CacheControl!.MaxAge.ShouldBe(TimeSpan.FromHours(1));
        (await response.Content.ReadAsByteArrayAsync(Ct)).ShouldBe(Picture);
        response.Content.Headers.ContentLength.ShouldBe(Picture.Length);
        var call = _gateway.AdsCalls.ShouldHaveSingleItem();
        (call.Method, call.Path).ShouldBe(("GET", "/api/ads/public/media/7"));
        call.Headers.ShouldNotContainKey("Cookie");
    }

    [Theory]
    [InlineData("/_ads/media/abc")]
    [InlineData("/_ads/media/7.png")]
    [InlineData("/_ads/media/-7")]
    [InlineData("/_ads/media/0")]
    [InlineData("/_ads/media/7/x")]
    [InlineData("/_ads/media/99999999999")]
    [InlineData("/_ads/media/..%2Ffloors")]
    public async Task OnlyANumberIsAPictureAndNothingElseIsForwarded(string path)
    {
        var response = await Get(path);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        _gateway.AdsCalls.ShouldBeEmpty();
    }

    [Fact]
    public async Task ARedirectIsFollowedOnlyToTheGatewayAndOnlyStoragesOwnIsShownToTheReader()
    {
        var inside = await Get("/_ads/media/8");
        inside.StatusCode.ShouldBe(HttpStatusCode.OK);
        inside.Headers.Location.ShouldBeNull();
        (await inside.Content.ReadAsByteArrayAsync(Ct)).ShouldBe(Picture);

        foreach (var outside in new[] { "/_ads/media/9", "/_ads/media/10" })
        {
            var response = await Get(outside);
            response.StatusCode.ShouldBe(HttpStatusCode.BadGateway);
            response.Headers.Location.ShouldBeNull();
            (await response.Content.ReadAsByteArrayAsync(Ct)).ShouldBeEmpty();
        }

        var stored = await Get("/_ads/media/12");
        stored.StatusCode.ShouldBe(HttpStatusCode.Found);
        stored.Headers.Location!.AbsoluteUri.ShouldBe("https://bucket.s3.test/a?X-Amz-Signature=a%2Fb");
        stored.Headers.CacheControl!.ToString().ShouldBe("no-store");
        lock (_gateway.Paths) _gateway.Paths.ShouldNotContain(p => p.Contains("evil") || p.Contains("bucket"));
    }

    [Fact]
    public async Task TheHouseCallsAreNotFoundWhenAdsAreOffAndUnavailableWhenTheAdsServerFails()
    {
        (await Get("/_ads/media/11")).StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);

        _app.Services.GetRequiredService<IOptionsMonitor<SiteOptions>>().CurrentValue.Ads.Enabled = false;
        _gateway.AdsCalls.Clear();
        (await Get("/_ads/media/7")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        foreach (var path in new[] { "house", "house-events" })
            (await _client.SendAsync(new HttpRequestMessage(HttpMethod.Post, "/api/site/web/_ads/" + path) { Content = new StringContent("{}") }, Ct))
                .StatusCode.ShouldBe(HttpStatusCode.NotFound);
        _gateway.AdsCalls.ShouldBeEmpty();
    }

    [Fact]
    public async Task ASignupIsForwardedWithTheClientAddressAndNothingElseOfTheRequest()
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/site/web/_audience/subscribe")
        {
            Content = new StringContent("""{"email":"a@example.com","language":"en","newsletter":true,"adId":false}""", Encoding.UTF8, "application/json")
        };
        request.Headers.Add("X-Forwarded-For", "9.9.9.9, 203.0.113.7");
        request.Headers.Add("Cookie", "secret=1");
        var response = await _client.SendAsync(request, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        response.Headers.CacheControl!.NoStore.ShouldBeTrue();
        var call = _gateway.AudienceCalls.ShouldHaveSingleItem();
        call.Path.ShouldBe("/api/audience/public/subscribe");
        call.Headers["X-Tenant"].ShouldBe("acme");
        call.Headers["X-Client-IP"].ShouldBe("203.0.113.7");
        call.Headers.ShouldNotContainKey("Cookie");
        call.Body.ShouldContain("a@example.com");
    }

    [Fact]
    public async Task ConfirmAndOptOutCallsCarryOnlyAValidToken()
    {
        (await Get("/_audience/confirm?token=abc.def_1-2")).StatusCode.ShouldBe(HttpStatusCode.OK);
        _gateway.AudienceCalls.Last().Path.ShouldBe("/api/audience/public/confirm?token=abc.def_1-2");

        var unsub = await Send(HttpMethod.Post, "/_audience/unsubscribe?token=abc.def_1-2");
        unsub.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        _gateway.AudienceCalls.Last().Path.ShouldBe("/api/audience/public/unsubscribe?token=abc.def_1-2");

        var before = _gateway.AudienceCalls.Count;
        (await Get("/_audience/confirm?token=a%20b")).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await Get("/_audience/confirm")).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        _gateway.AudienceCalls.Count.ShouldBe(before);
    }

    [Fact]
    public async Task ALargeSignupIsRefusedAndOtherAudiencePathsAreNotForwarded()
    {
        var big = new HttpRequestMessage(HttpMethod.Post, "/api/site/web/_audience/subscribe") { Content = new StringContent(new string('x', 3000)) };
        (await _client.SendAsync(big, Ct)).StatusCode.ShouldBe(HttpStatusCode.RequestEntityTooLarge);
        (await Get("/_audience/export")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        _gateway.AudienceCalls.ShouldBeEmpty();
    }

    [Fact]
    public async Task TheNewsletterPageIsServedWithItsOwnPolicy()
    {
        var page = await Get("/newsletter");

        page.StatusCode.ShouldBe(HttpStatusCode.OK);
        page.Headers.CacheControl!.NoStore.ShouldBeTrue();
        page.Content.Headers.ContentType!.MediaType.ShouldBe("text/html");
        string.Join(";", page.Headers.GetValues("Content-Security-Policy")).ShouldContain("connect-src 'self'");
        page.Headers.GetValues("X-Robots-Tag").ShouldContain("noindex");
        (await page.Content.ReadAsStringAsync(Ct)).ShouldContain("data-version=\"2026-test\"");
    }

    [Fact]
    public async Task APageHasItsHeadersAndIsRevalidatedWithItsETag()
    {
        var first = await Get("/news/local/" + Uri.EscapeDataString("مرحبا"));

        first.StatusCode.ShouldBe(HttpStatusCode.OK);
        first.Content.Headers.ContentType!.ToString().ShouldBe("text/html; charset=utf-8");
        first.Headers.CacheControl!.ToString().ShouldBe("public, must-revalidate, max-age=0");
        first.Headers.GetValues("X-Content-Type-Options").ShouldBe(["nosniff"]);
        // The module's default reader formats (contextual): the chooser's own script may run, and nothing else.
        first.Headers.GetValues("Content-Security-Policy").ShouldBe([FormatScript.PageCsp(null)]);
        var body = await first.Content.ReadAsStringAsync(Ct);
        body.ShouldContain("dir=\"rtl\"");
        body.ShouldContain($"<script src=\"{FormatScript.Url}\" defer></script>");
        _gateway.Paths.ShouldContain(p => p.StartsWith("/api/content/public/resolve?prefix=news%2Flocal&slug=%D9%85"));

        var again = await Get("/news/local/" + Uri.EscapeDataString("مرحبا"), ("If-None-Match", first.Headers.ETag!.Tag));
        again.StatusCode.ShouldBe(HttpStatusCode.NotModified);
        (await again.Content.ReadAsByteArrayAsync(Ct)).ShouldBeEmpty();
    }

    private static readonly string DesignedPath = "/news/local/" + Uri.EscapeDataString("مرحبا");
    private const string Iphone = "Mozilla/5.0 (iPhone; CPU iPhone OS 17_0 like Mac OS X) AppleWebKit/605.1.15 Mobile/15E148 Safari/604.1";
    private const string Windows = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/120.0 Safari/537.36";

    [Fact]
    public async Task AResponsiveDesignAsksForOneViewlessPageAndDoesNotVary()
    {
        _gateway.DesignOutputs = "responsive";

        var phone = await Get(DesignedPath, ("Sec-CH-UA-Mobile", "?1"));
        var desktop = await Get(DesignedPath, ("User-Agent", Windows));

        foreach (var response in new[] { phone, desktop })
        {
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            response.Headers.GetValues("Accept-CH").ShouldBe(["Sec-CH-UA-Mobile"]);
            response.Headers.Vary.ShouldNotContain("Sec-CH-UA-Mobile");
            response.Headers.Vary.ShouldNotContain("User-Agent");
            (await response.Content.ReadAsStringAsync(Ct)).ShouldContain("design:page");
        }
        // One request to the renderer for both devices: the second came from Site's cache.
        _gateway.Paths.Where(p => p.StartsWith("/api/contentdesigner/render/")).ShouldBe(["/api/contentdesigner/render/p1?culture=ar"]);
    }

    [Theory]
    [InlineData("?1", Iphone, "design:page", 1)] // the base page, no second request
    [InlineData("?0", Windows, "design:desktop", 2)]
    [InlineData(null, Windows, "design:desktop", 2)]
    [InlineData(null, Iphone, "design:page", 1)]
    public async Task APerViewDesignIsPickedByDeviceOnOneUrlAndVaries(string? hint, string userAgent, string expected, int renderCalls)
    {
        _gateway.DesignOutputs = "mobile,desktop";
        var headers = new List<(string, string)> { ("User-Agent", userAgent) };
        if (hint is not null) headers.Add(("Sec-CH-UA-Mobile", hint));

        var response = await Get(DesignedPath, [.. headers]);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(Ct)).ShouldContain(expected);
        response.Headers.Vary.ShouldContain("Sec-CH-UA-Mobile");
        response.Headers.Vary.ShouldContain("User-Agent");
        response.Headers.GetValues("Accept-CH").ShouldBe(["Sec-CH-UA-Mobile"]);
        _gateway.Paths.Where(p => p.StartsWith("/api/contentdesigner/render/")).Count().ShouldBe(renderCalls);
        if (renderCalls == 2) _gateway.Paths.ShouldContain("/api/contentdesigner/render/p1?culture=ar&view=desktop");
    }

    [Fact]
    public async Task AFormatIsServedNotIndexedAndOnlyWhenThePostsKindHasIt()
    {
        var path = "/news/local/" + Uri.EscapeDataString("مرحبا");

        var skim = await Get(path + "?format=full-skim");
        skim.StatusCode.ShouldBe(HttpStatusCode.OK);
        skim.Headers.GetValues("X-Robots-Tag").ShouldBe(["noindex"]);
        var html = await skim.Content.ReadAsStringAsync(Ct);
        html.ShouldContain("<meta name=\"robots\" content=\"noindex\"><link rel=\"canonical\" href=\"");
        html.ShouldContain(path + "\"></head>");
        html.Split("rel=\"canonical\"").Length.ShouldBe(2);
        html.ShouldContain("data-df-display=\"full-skim\"");
        html.ShouldNotContain("site-formats");
        _gateway.Paths.ShouldContain("/api/content/public/p1/render?display=full-skim&culture=ar");

        // Cached like any answer: the format is part of the key.
        await Get(path + "?format=full-skim");
        _gateway.Paths.Count(p => p.Contains("display=full-skim")).ShouldBe(1);

        (await Get(path + "?format=full-listen")).StatusCode.ShouldBe(HttpStatusCode.NoContent); // the starter layout came back: no such format for this post, and no failing request
        (await Get(path + "?format=full-photo-story")).StatusCode.ShouldBe(HttpStatusCode.NotFound); // not allowed
        (await Get(path + "?format=card")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        var standard = await Get(path + "?format=full&lang=ar");
        standard.StatusCode.ShouldBe(HttpStatusCode.MovedPermanently);
        standard.Headers.Location!.OriginalString.ShouldBe(path + "?lang=ar");
        var moved = await Get("/news/old?format=full-skim");
        moved.Headers.Location!.OriginalString.ShouldBe(path + "?format=full-skim");
    }

    [Fact]
    public async Task APageNamesItsOwnLanguageAndOtherAnswersNone()
    {
        var page = await Get("/news/local/" + Uri.EscapeDataString("مرحبا"));
        page.Content.Headers.ContentLanguage.ShouldBe(["ar"]);

        var script = await Get(FormatScript.Url);
        script.Content.Headers.ContentLanguage.ShouldBeEmpty();
    }

    [Fact]
    public async Task TheChoosersScriptIsKeptForAYear()
    {
        var script = await Get(FormatScript.Url);

        script.StatusCode.ShouldBe(HttpStatusCode.OK);
        script.Content.Headers.ContentType!.ToString().ShouldBe(FormatScript.ContentType);
        script.Headers.CacheControl!.ToString().ShouldBe("public, max-age=31536000, immutable");
        var text = await script.Content.ReadAsStringAsync(Ct);
        text.ShouldContain("sendBeacon");
        text.ShouldNotContain("/*");
        Encoding.UTF8.GetByteCount(text).ShouldBeLessThan(7 * 1024);
    }

    [Fact]
    public async Task Module_Readers_settings_set_the_mode_of_the_tenants_pages()
    {
        var path = "/news/local/" + Uri.EscapeDataString("مرحبا");
        await using (var scope = _app.Services.CreateAsyncScope())
        {
            var handler = new FormatSettingsHandler(scope.ServiceProvider.GetRequiredService<ISiteState>());
            await handler.HandleAsync(new IntegrationEnvelope(Guid.NewGuid(), FormatSettingsHandler.EventType, "acme", "site",
                DateTimeOffset.UtcNow, "c", "readers", System.Text.Json.JsonSerializer.SerializeToElement(
                    new { hosts = new[] { "news.example" }, formats = new { consent = "off", exploration = 10, allowed = new[] { "full" } } },
                    IntegrationEnvelope.JsonOptions)), Ct);
            await scope.ServiceProvider.GetRequiredService<SiteDbContext>().SaveChangesAsync(Ct);
        }

        var page = await Get(path);
        (await page.Content.ReadAsStringAsync(Ct)).ShouldNotContain("site-formats");
        page.Headers.GetValues("Content-Security-Policy").ShouldBe([DefaultTemplate.PageCsp]);
        (await Get(path + "?format=full-skim")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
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
        moved.Headers.Location!.OriginalString.ShouldBe($"/news/local/{Uri.EscapeDataString("مرحبا")}");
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
    public async Task UnknownAddressesAreNotFoundPages()
    {
        foreach (var path in new[] { "/nothing", "/news/..%2F..%2Fadmin", "/de/" })
        {
            var response = await Get(path);
            response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("/")]
    public async Task TheRootGoesToTheDefaultLanguagesHome(string path)
    {
        var root = await Get(path);

        root.StatusCode.ShouldBe(HttpStatusCode.MovedPermanently);
        root.Headers.Location!.OriginalString.ShouldBe("/en/");
    }

    [Fact]
    public async Task TheHomePageIsServedAtItsFolderWithItsSlash()
    {
        _gateway.Seo = true;

        var home = await Get("/ar/", ("X-Forwarded-Host", "news.example"));

        home.StatusCode.ShouldBe(HttpStatusCode.OK);
        home.Headers.GetValues("Content-Security-Policy").ShouldBe([DefaultTemplate.ListCsp]);
        var html = await home.Content.ReadAsStringAsync(Ct);
        html.ShouldContain("<html lang=\"ar\" dir=\"rtl\">");
        html.ShouldContain("<title>اليومية</title>");
        html.ShouldContain("<article data-df-display=\"card\">خبر</article>");
        html.ShouldContain("href=\"/ar/feed.xml\"");
        _gateway.Paths.ShouldContain("/api/content/public/lists/ar?page=1&pageSize=20&display=card&heading=2");
        _gateway.Paths.ShouldContain("/api/seo/site/head.json?page=home&language=ar&pageNumber=1");

        var bare = await Get("/ar", ("X-Forwarded-Host", "news.example"));
        bare.StatusCode.ShouldBe(HttpStatusCode.MovedPermanently);
        bare.Headers.Location!.OriginalString.ShouldBe("/ar/");

        var second = await Get("/ar/?page=1", ("X-Forwarded-Host", "news.example"));
        second.Headers.Location!.OriginalString.ShouldBe("/ar/");
    }

    [Fact]
    public async Task CrawlFilesAreForwardedToModuleSeoWithTheirHeaders()
    {
        _gateway.Seo = true;

        var feed = await Get("/ar/feed.xml", ("X-Forwarded-Host", "news.example"));

        feed.StatusCode.ShouldBe(HttpStatusCode.OK);
        feed.Content.Headers.ContentType!.ToString().ShouldBe("application/rss+xml; charset=utf-8");
        feed.Headers.CacheControl!.ToString().ShouldBe("public, max-age=300");
        (await feed.Content.ReadAsStringAsync(Ct)).ShouldBe("<rss/>");
        _gateway.Paths.ShouldContain("/api/seo/site/ar/feed.xml");

        (await Get("/sitemap-posts-1999-01.xml", ("X-Forwarded-Host", "news.example"))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task AnotherHostGoesToThePrimaryHost()
    {
        _gateway.Seo = true;

        var moved = await Get("/ar/news/x?a=1", ("X-Forwarded-Host", "old.example"), ("X-Forwarded-Proto", "https"));

        moved.StatusCode.ShouldBe(HttpStatusCode.MovedPermanently);
        moved.Headers.Location!.OriginalString.ShouldBe("https://news.example/ar/news/x?a=1");
    }

    [Fact]
    public async Task AManualRedirectIsApplied()
    {
        _gateway.Seo = true;

        var moved = await Get("/old-section", ("X-Forwarded-Host", "news.example"));

        moved.StatusCode.ShouldBe(HttpStatusCode.MovedPermanently);
        moved.Headers.Location!.OriginalString.ShouldBe("/ar/politics");
        (await Get("/gone", ("X-Forwarded-Host", "news.example"))).StatusCode.ShouldBe(HttpStatusCode.Gone);
    }

    [Fact]
    public async Task NotIndexableEveryAnswerIsNoindexAndRobotsDisallowsAll()
    {
        _indexing.Indexable = false;

        var robots = await Get("/robots.txt");
        (await robots.Content.ReadAsStringAsync(Ct)).ShouldBe("User-agent: *\nDisallow: /\n");
        robots.Headers.GetValues("X-Robots-Tag").ShouldBe(["noindex"]);

        var page = await Get("/news/local/" + Uri.EscapeDataString("مرحبا"));
        page.Headers.GetValues("X-Robots-Tag").ShouldBe(["noindex"]);
        var html = await page.Content.ReadAsStringAsync(Ct);
        html.ShouldContain("<meta name=\"robots\" content=\"noindex\">");
        html.ShouldContain("class=\"site-staging\"");
    }

    [Fact]
    public async Task TheRouteIsAnonymousAndAnswersOnlyReads()
    {
        var endpoints = ((IEndpointRouteBuilder)_app).DataSources.SelectMany(s => s.Endpoints).OfType<RouteEndpoint>().ToList();
        // Every route is anonymous: the site's pages, the three calls the header-bidding script makes, the four of the newsletter pages, and the brand files.
        endpoints.ShouldAllBe(e => e.Metadata.GetMetadata<Microsoft.AspNetCore.Authorization.IAllowAnonymous>() != null);
        // The public page and the module pages' post form share one address: they differ by method.
        var methods = endpoints.GroupBy(e => e.RoutePattern.RawText!).ToDictionary(g => g.Key, g => g.SelectMany(e => e.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods).ToArray());
        methods.Keys.ShouldBe(["/api/site/web/{**path}", "/api/site/web/_ads/floors", "/api/site/web/_ads/currency.json", "/api/site/web/_ads/analytics",
            "/api/site/web/_ads/house", "/api/site/web/_ads/house-events", "/api/site/web/_ads/media/{id:int}", "/api/site/web/_ads/plan", "/api/site/web/_ads/video-events", "/api/site/web/_audience/confirm", "/api/site/web/_audience/unsubscribe", "/api/site/web/_audience/withdraw-ad-id", "/api/site/web/_audience/subscribe", "/api/site/web/preview/{token}", "/api/site/web/_brand/{file}"], ignoreOrder: true);
        methods["/api/site/web/_brand/{file}"].ShouldBe(["GET", "HEAD"], ignoreOrder: true);
        methods["/api/site/web/preview/{token}"].ShouldBe(["GET"]);
        methods["/api/site/web/_audience/confirm"].ShouldBe(["GET"]);
        methods["/api/site/web/_audience/subscribe"].ShouldBe(["POST"]);
        methods["/api/site/web/{**path}"].ShouldBe(["GET", "HEAD", "POST"], ignoreOrder: true);
        methods["/api/site/web/_ads/analytics"].ShouldBe(["POST"]);
        methods["/api/site/web/_ads/house"].ShouldBe(["POST"]);
        methods["/api/site/web/_ads/house-events"].ShouldBe(["POST"]);
        methods["/api/site/web/_ads/media/{id:int}"].ShouldBe(["GET"]);
        methods["/api/site/web/_ads/plan"].ShouldBe(["GET"]);
        methods["/api/site/web/_ads/video-events"].ShouldBe(["POST"]);
        (await Send(HttpMethod.Delete, "/news/x")).StatusCode.ShouldBe(HttpStatusCode.MethodNotAllowed);
        // A post to a page that takes no form is not a 405 but a 415 (no form) or a 404 (nothing accepts it): it never reaches a module.
        (await Send(HttpMethod.Post, "/news/x")).StatusCode.ShouldBe(HttpStatusCode.UnsupportedMediaType);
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

    private sealed class Indexing : IEnvironmentIndexing
    {
        public bool Indexable { get; set; } = true;
    }

    /// <summary>A few bytes that are not text (a PNG signature, then values above 127 and a zero).</summary>
    private static readonly byte[] Picture = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0xFF, 0xFE, 0x80];

    private sealed class Gateway : HttpMessageHandler
    {
        public List<string> Paths { get; } = [];

        /// <summary>The calls made to the Audience service.</summary>
        public List<(string Method, string Path, Dictionary<string, string> Headers, string Body)> AudienceCalls { get; } = [];

        /// <summary>The calls made to the Ads Server (method, path, headers, body).</summary>
        public List<(string Method, string Path, Dictionary<string, string> Headers, string Body)> AdsCalls { get; } = [];

        /// <summary>ContentDesigner's <c>X-Design-Outputs</c> for post p1's design; null: it has no design.</summary>
        public string? DesignOutputs { get; set; }

        /// <summary>Whether Module.Seo is active for the tenant (without it nothing is mapped at its routes).</summary>
        public bool Seo { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.PathAndQuery;
            lock (Paths) Paths.Add(path);
            if (path.StartsWith("/api/contentdesigner/render/p1") && DesignOutputs is not null)
            {
                var view = path.Contains("view=desktop") ? "desktop" : "page";
                var designed = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent($"<!doctype html><html lang=\"ar\"><head><title>t</title></head><body>design:{view}</body></html>", System.Text.Encoding.UTF8, "text/html")
                };
                designed.Headers.TryAddWithoutValidation("X-Design-Outputs", DesignOutputs);
                return Task.FromResult(designed);
            }
            if (path.StartsWith("/api/content/preview/"))
                return Respond(path == "/api/content/preview/" + Secret ? HttpStatusCode.OK : HttpStatusCode.NotFound,
                    path == "/api/content/preview/" + Secret ? "<!doctype html><html><body>working copy</body></html>" : "{}",
                    path == "/api/content/preview/" + Secret ? "text/html" : "application/problem+json");
            if (path.StartsWith("/api/audience/public/"))
            {
                AudienceCalls.Add((request.Method.Method, path, request.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value), StringComparer.OrdinalIgnoreCase),
                    request.Content is null ? "" : request.Content.ReadAsStringAsync(ct).GetAwaiter().GetResult()));
                if (path.StartsWith("/api/audience/public/wording")) return Respond(HttpStatusCode.OK,
                    """{"version":"2026-test","language":"en","newsletter":"Send me the newsletter.","adId":"Use my email as an anonymous ad ID."}""", "application/json");
                if (path == "/api/audience/public/subscribe") return Respond(HttpStatusCode.Accepted, """{"status":"check-your-email"}""", "application/json");
                if (path.StartsWith("/api/audience/public/confirm")) return Respond(HttpStatusCode.OK, """{"newsletter":true,"adId":false}""", "application/json");
                return Respond(HttpStatusCode.NoContent, "", "text/plain");
            }
            if (path == "/api/storage/public/kept.png")
            {
                var kept = new HttpResponseMessage(HttpStatusCode.Found) { RequestMessage = request };
                kept.Headers.Location = new Uri("https://bucket.s3.test/a?X-Amz-Signature=a%2Fb");
                return Task.FromResult(kept);
            }
            if (path.StartsWith("/api/ads/public/"))
            {
                AdsCalls.Add((request.Method.Method, path, request.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value), StringComparer.OrdinalIgnoreCase),
                    request.Content is null ? "" : request.Content.ReadAsStringAsync(ct).GetAwaiter().GetResult()));
                if (path == "/api/ads/public/floors")
                {
                    var floors = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"floorProvider":"ads-server"}""", System.Text.Encoding.UTF8, "application/json") };
                    floors.Headers.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { Public = true, MaxAge = TimeSpan.FromSeconds(300) };
                    floors.Headers.Vary.Add("CF-IPCountry");
                    return Task.FromResult(floors);
                }
                if (path == "/api/ads/public/analytics") return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
                if (path == "/api/ads/public/currency.json") return Respond(HttpStatusCode.NotFound, """{"status":404,"detail":"Header bidding is off for this site."}""", "application/problem+json");
                if (path == "/api/ads/public/house")
                {
                    var house = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"slots":{"top":{"outcome":"bid"}}}""", System.Text.Encoding.UTF8, "application/json") };
                    house.Headers.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { Private = true, NoStore = true };
                    house.Headers.Vary.Add("CF-IPCountry");
                    return Task.FromResult(house);
                }
                if (path == "/api/ads/public/video-events") return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
                if (path.StartsWith("/api/ads/public/plan?"))
                {
                    if (path.Contains("section=absent")) return Respond(HttpStatusCode.NotFound, "", "text/plain");
                    if (path.Contains("section=down")) return Respond(HttpStatusCode.InternalServerError, "", "text/plain");
                    if (path.Contains("section=none")) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
                    var plan = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"type":"mudtail-ad-plan"}""", System.Text.Encoding.UTF8, "application/json") };
                    plan.Headers.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { Public = true, MaxAge = TimeSpan.FromHours(1) };
                    return Task.FromResult(plan);
                }
                if (path == "/api/ads/public/house-events") return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
                if (path == "/api/ads/public/media/7")
                {
                    var picture = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Picture) };
                    picture.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png");
                    picture.Headers.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { Public = true, MaxAge = TimeSpan.FromHours(1) };
                    return Task.FromResult(picture);
                }
                if (path == "/api/ads/public/media/8" || path == "/api/ads/public/media/9" || path == "/api/ads/public/media/10"
                    || path == "/api/ads/public/media/12")
                {
                    var moved = new HttpResponseMessage(HttpStatusCode.Found) { RequestMessage = request };
                    moved.Headers.Location = new Uri(path switch
                    {
                        "/api/ads/public/media/8" => "/api/ads/public/files/a.png",
                        "/api/ads/public/media/9" => "http://evil.test/a.png",
                        "/api/ads/public/media/12" => "/api/storage/public/kept.png",
                        _ => "http://gateway.test.evil.test/a.png"
                    }, UriKind.RelativeOrAbsolute);
                    return Task.FromResult(moved);
                }
                if (path == "/api/ads/public/files/a.png")
                {
                    var stored = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Picture) };
                    stored.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png");
                    return Task.FromResult(stored);
                }
                if (path == "/api/ads/public/media/11") return Respond(HttpStatusCode.InternalServerError, "", "text/plain");
                return Respond(HttpStatusCode.NotFound, "", "text/plain");
            }
            if (path.StartsWith("/api/seo/site/"))
            {
                if (!Seo) return Respond(HttpStatusCode.NotFound, "", "text/plain");
                if (path == "/api/seo/site/settings.json") return Respond(HttpStatusCode.OK, """
                    {"version":3,"indexable":true,"amp":false,"primaryHost":"news.example","hosts":{"ar":"news.example","en":"news.example"},
                     "languages":["ar","en"],"tagPrefix":"/tags","thinTagThreshold":3,"llmsTxt":false}
                    """, "application/json");
                if (path == "/api/seo/site/redirects.json") return Respond(HttpStatusCode.OK,
                    """{"items":[{"from":"/old-section","to":"/ar/politics","status":301},{"from":"/gone","to":null,"status":410}]}""", "application/json");
                if (path.StartsWith("/api/seo/site/head.json")) return Respond(HttpStatusCode.OK,
                    """{"page":"home","language":"ar","pageNumber":1,"title":"اليومية","description":"أخبار","noindex":false}""", "application/json");
                if (path == "/api/seo/site/ar/feed.xml")
                {
                    var feed = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<rss/>", System.Text.Encoding.UTF8, "application/rss+xml") };
                    feed.Headers.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { Public = true, MaxAge = TimeSpan.FromSeconds(300) };
                    return Task.FromResult(feed);
                }
                return Respond(HttpStatusCode.NotFound, """{"status":404}""", "application/problem+json");
            }
            if (path.StartsWith("/api/content/public/lists/ar?")) return Respond(HttpStatusCode.OK, """
                {"language":"ar","page":1,"pageSize":20,"total":1,"items":[{"publicId":"p1","title":"خبر","firstPublishedAt":"2026-12-04T08:00:00Z",
                 "path":"/ar/news/khabar","html":"<article data-df-display=\"card\">خبر</article>"}]}
                """, "application/json");
            if (path.Contains("slug=broken")) return Respond(HttpStatusCode.InternalServerError, "{}", "application/json");
            if (path.Contains("slug=old")) return Respond(HttpStatusCode.OK, """{"status":"moved","publicId":"p1","location":"/news/local/مرحبا"}""", "application/json");
            if (path.Contains("slug=%D9%85")) return Respond(HttpStatusCode.OK, """
                {"status":"found","publicId":"p1","post":{"publicId":"p1","title":"مرحبا","publishedAt":"2026-11-28T10:00:00Z",
                 "document":{"schemaId":"post.news","content":{},"children":[]},"urlPrefix":"news/local","canonicalPath":"/news/local/مرحبا"}}
                """, "application/json");
            if (path.StartsWith("/api/content/public/resolve")) return Respond(HttpStatusCode.NotFound, """{"status":404}""", "application/problem+json");
            // Content's render: the kind has a Skim display; for any other key it falls back to its starter layout.
            if (path.StartsWith("/api/content/public/p1/render?display="))
            {
                var display = path.Contains("display=full-skim&") ? "full-skim" : "starter";
                return Respond(HttpStatusCode.OK, $"<!doctype html><html lang=\"ar\"><head><title>t</title><link rel=\"canonical\" href=\"/news/local/x\"></head><body><article data-df-display=\"{display}\">{display}</article></body></html>", "text/html");
            }
            return Respond(HttpStatusCode.NotFound, "", "text/plain");
        }

        private static Task<HttpResponseMessage> Respond(HttpStatusCode status, string body, string type) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, System.Text.Encoding.UTF8, type) });
    }
}
