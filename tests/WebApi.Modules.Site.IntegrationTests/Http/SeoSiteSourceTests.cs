using System.Net;
using soft.square.net.WebApi.Modules.Site.Infrastructure.Http;
using soft.square.net.WebApi.Modules.Site.UseCases;
using soft.square.net.WebApi.Modules.Site.UseCases.Seo;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;
using static soft.square.net.WebApi.Modules.Site.IntegrationTests.Http.ContentSiteSourceTests;

namespace soft.square.net.WebApi.Modules.Site.IntegrationTests.Http;

/// <summary>Module.Seo's answers over HTTP: its settings, redirects, head values and crawl files.</summary>
public sealed class SeoSiteSourceTests
{
    private readonly FakeGateway _gateway = new();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private SeoSiteSource Source() =>
        new(new SiteHttpClient(_gateway, TimeSpan.FromSeconds(5)), new TestTenant("acme"),
            new ContentSiteSourceTests.Monitor(new SiteOptions { ApiBaseUrl = "http://gateway.test" }));

    [Fact]
    public async Task TheSettingsAreReadAnonymouslyForTheTenant()
    {
        _gateway.Answer(HttpStatusCode.OK, """
            {"version":7,"indexable":true,"amp":false,"primaryHost":"www.example.com","hosts":{"ar":"www.example.com","en":"en.example.com"},
             "languages":["ar","en"],"tagPrefix":"/tags","thinTagThreshold":3,"llmsTxt":false}
            """);

        var settings = (await Source().GetSettingsAsync(Ct))!;

        var request = _gateway.Requests.ShouldHaveSingleItem();
        request.RequestUri!.AbsoluteUri.ShouldBe("http://gateway.test/api/seo/site/settings.json");
        request.Headers.GetValues("X-Tenant").ShouldBe(["acme"]);
        request.Headers.Authorization.ShouldBeNull();
        settings.Version.ShouldBe(7);
        settings.Hosts["en"].ShouldBe("en.example.com");
        settings.Languages.ShouldBe(["ar", "en"]);
        settings.TagPrefix.ShouldBe("/tags");
    }

    /// <summary>Anonymous routes: the platform's 401 is its answer for a route nothing is mapped at.</summary>
    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Unauthorized)]
    public async Task NothingAtTheRouteMeansModuleSeoIsNotActive(HttpStatusCode status)
    {
        _gateway.Answer(status, "", null);

        (await Source().GetSettingsAsync(Ct)).ShouldBeNull();
        (await Source().GetRedirectsAsync(Ct)).ShouldBeEmpty();
        (await Source().GetFileAsync("robots.txt", Ct)).ShouldBeNull();
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task AnyOtherAnswerIsAFailure(HttpStatusCode status)
    {
        _gateway.Answer(status, "{}");

        await Should.ThrowAsync<SiteSourceException>(() => Source().GetSettingsAsync(Ct));
        await Should.ThrowAsync<SiteSourceException>(() => Source().GetFileAsync("sitemap.xml", Ct));
    }

    [Fact]
    public async Task TheProfileOfALanguageIsReadAnonymouslyForTheTenant()
    {
        _gateway.Answer(HttpStatusCode.OK, """
            {"language":"ar","name":"اليومية","alternateName":null,"logo":{"url":"https://cdn.example.com/logo.png","width":512,"height":512},
             "sameAs":["https://www.wikidata.org/wiki/Q1"]}
            """);

        var profile = (await Source().GetProfileAsync("ar", Ct))!;

        var request = _gateway.Requests.ShouldHaveSingleItem();
        request.RequestUri!.AbsoluteUri.ShouldBe("http://gateway.test/api/seo/site/profile.json?language=ar");
        request.Headers.GetValues("X-Tenant").ShouldBe(["acme"]);
        request.Headers.Authorization.ShouldBeNull();
        profile.Name.ShouldBe("اليومية");
        profile.AlternateName.ShouldBeNull();
        profile.Logo.ShouldBe(new SeoImage("https://cdn.example.com/logo.png", 512, 512));
        profile.SameAs.ShouldBe(["https://www.wikidata.org/wiki/Q1"]);
    }

    [Fact]
    public async Task AModuleSeoWithNoProfileRouteGivesNoProfile()
    {
        _gateway.Answer(HttpStatusCode.NotFound, "", null);

        (await Source().GetProfileAsync("ar", Ct)).ShouldBeNull();
    }

    [Fact]
    public async Task TheRedirectsAreRead()
    {
        _gateway.Answer(HttpStatusCode.OK, """{"items":[{"from":"/old","to":"/ar/news","status":301},{"from":"/gone","to":null,"status":410}]}""");

        (await Source().GetRedirectsAsync(Ct)).ShouldBe([new SeoRedirect("/old", "/ar/news", 301), new SeoRedirect("/gone", null, 410)]);
        _gateway.Requests[0].RequestUri!.AbsolutePath.ShouldBe("/api/seo/site/redirects.json");
    }

    [Fact]
    public async Task TheHeadIsAskedWithThePagesNameDescriptionAndConcept()
    {
        _gateway.Answer(HttpStatusCode.OK, """{"page":"tag","language":"ar","pageNumber":2,"title":"المترو – صفحة 2 – اليومية","description":"d","noindex":true,"noindexReason":"thin"}""");

        var head = await Source().GetHeadAsync(new SeoHeadQuery(SeoHeadQuery.Tag, "ar", 2, "المترو", "عن & المترو", "kw-9"), Ct);

        _gateway.Requests[0].RequestUri!.PathAndQuery.ShouldBe(
            "/api/seo/site/head.json?page=tag&language=ar&pageNumber=2&name=" + Uri.EscapeDataString("المترو")
            + "&description=" + Uri.EscapeDataString("عن & المترو") + "&concept=kw-9");
        head.ShouldBe(new SeoHead("المترو – صفحة 2 – اليومية", "d", true, "thin"));
    }

    [Fact]
    public async Task AFileKeepsItsTypeAndCachingAndItsNotFoundIsAnAnswer()
    {
        _gateway.Answer(HttpStatusCode.OK, "<urlset/>", "application/xml", cacheControl: "public, max-age=60");

        var file = (await Source().GetFileAsync("ar/" + "سياسة" + "/feed.xml", Ct))!;

        _gateway.Requests[0].RequestUri!.AbsolutePath.ShouldBe("/api/seo/site/ar/" + Uri.EscapeDataString("سياسة") + "/feed.xml");
        file.Status.ShouldBe(200);
        file.Body.ShouldBe("<urlset/>");
        file.ContentType.ShouldBe("application/xml; charset=utf-8");
        file.CacheControl.ShouldBe("public, max-age=60");

        _gateway.Answer(HttpStatusCode.NotFound, """{"status":404}""", "application/problem+json");
        (await Source().GetFileAsync("sitemap-posts-1999-01.xml", Ct))!.Status.ShouldBe(404);
        _gateway.Answer(HttpStatusCode.ServiceUnavailable, "{}", "application/problem+json");
        (await Source().GetFileAsync("sitemap.xml", Ct))!.Status.ShouldBe(503);
    }
}
