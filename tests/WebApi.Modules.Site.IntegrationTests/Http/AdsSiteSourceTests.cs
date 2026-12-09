using System.Net;
using soft.square.net.WebApi.Modules.Site.Infrastructure.Http;
using soft.square.net.WebApi.Modules.Site.UseCases;
using soft.square.net.WebApi.Modules.Site.UseCases.Ads;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;
using static soft.square.net.WebApi.Modules.Site.IntegrationTests.Http.ContentSiteSourceTests;

namespace soft.square.net.WebApi.Modules.Site.IntegrationTests.Http;

/// <summary>The Ads Server's answers over HTTP: a page's ads config and ads.txt.</summary>
public sealed class AdsSiteSourceTests
{
    private const string Config = """
        {"enabled":true,"gpt":{"networkCode":"1234567","lazy":{"fetchMarginPercent":200,"renderMarginPercent":100}},
         "cmp":{"kind":"google","publisherId":"ca-pub-1234567890123456"},"label":{"ar":"إعلان","en":"Advertisement"},
         "targeting":{"section":"sports","lang":"ar","post":"abc123"},
         "slots":[{"id":"top","type":"top-banner","adUnit":"/1234567/site/sports/top","sizes":[{"minWidth":0,"sizes":[[320,50]]}],
                   "reserve":{"mobile":100,"desktop":250}},
                  {"id":"in-1","type":"in-article","after":3,"adUnit":"/1234567/site/sports/in","sizes":[]},
                  {"id":"anchor","type":"mobile-anchor","adUnit":"/1234567/site/anchor","sizes":[],"closable":true}]}
        """;

    private readonly FakeGateway _gateway = new();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private AdsSiteSource Source() =>
        new(new SiteHttpClient(_gateway, TimeSpan.FromSeconds(5)), new TestTenant("acme"),
            new ContentSiteSourceTests.Monitor(new SiteOptions { ApiBaseUrl = "http://gateway.test" }));

    [Fact]
    public async Task APagesConfigIsReadAnonymouslyForTheTenant()
    {
        _gateway.Answer(HttpStatusCode.OK, Config);

        var page = (await Source().GetPageAsync(new AdsPageQuery("abc123", "34", "ar"), Ct))!;

        var request = _gateway.Requests.ShouldHaveSingleItem();
        request.RequestUri!.AbsoluteUri.ShouldBe("http://gateway.test/api/ads/public/page?post=abc123&section=34&lang=ar");
        request.Headers.GetValues("X-Tenant").ShouldBe(["acme"]);
        request.Headers.Authorization.ShouldBeNull();
        page.Enabled.ShouldBeTrue();
        page.Slots.ShouldBe([new AdsSlot("top", "top-banner", null), new AdsSlot("in-1", "in-article", 3), new AdsSlot("anchor", "mobile-anchor", null)]);
        page.CmpPublisherId.ShouldBe("pub-1234567890123456");
        // The whole config for the plugin, the label escaped (no character of it can end the script block).
        page.Config.ShouldContain("\"reserve\":{\"mobile\":100,\"desktop\":250}");
        page.Config.ShouldNotContain("إعلان");
        page.Config.ShouldNotContain("<");
    }

    [Fact]
    public async Task APageWithoutASectionIsAskedWithoutOne()
    {
        _gateway.Answer(HttpStatusCode.OK, Config);

        await Source().GetPageAsync(new AdsPageQuery("abc123", null, "en"), Ct);

        _gateway.Requests.ShouldHaveSingleItem().RequestUri!.PathAndQuery.ShouldBe("/api/ads/public/page?post=abc123&lang=en");
    }

    [Fact]
    public async Task TheAdsServersNotFoundProblemIsAPageWithoutAds()
    {
        _gateway.Answer(HttpStatusCode.NotFound, """{"title":"Not Found","status":404,"detail":"No ads: post off"}""", "application/problem+json");

        (await Source().GetPageAsync(new AdsPageQuery("abc123", null, "ar"), Ct)).ShouldBe(AdsPage.None);
    }

    /// <summary>Anonymous routes: a 404 without a problem, or the platform's 401, is "nothing mapped at the route".</summary>
    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Unauthorized)]
    public async Task NothingAtTheRouteMeansTheAdsServerIsNotActive(HttpStatusCode status)
    {
        _gateway.Answer(status, "", null);

        (await Source().GetPageAsync(new AdsPageQuery("abc123", null, "ar"), Ct)).ShouldBeNull();
        (await Source().GetAdsTxtAsync(Ct)).ShouldBeNull();
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task AnyOtherAnswerIsAFailure(HttpStatusCode status)
    {
        _gateway.Answer(status, "{}");

        await Should.ThrowAsync<SiteSourceException>(() => Source().GetPageAsync(new AdsPageQuery("abc123", null, "ar"), Ct));
        await Should.ThrowAsync<SiteSourceException>(() => Source().GetAdsTxtAsync(Ct));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[1,2]")]
    public async Task AnAnswerThatIsNotAConfigIsAFailure(string body)
    {
        _gateway.Answer(HttpStatusCode.OK, body);

        await Should.ThrowAsync<SiteSourceException>(() => Source().GetPageAsync(new AdsPageQuery("abc123", null, "ar"), Ct));
    }

    [Fact]
    public async Task AnUnreachableAdsServerIsAFailure()
    {
        _gateway.Failure = new HttpRequestException("refused");

        await Should.ThrowAsync<SiteSourceException>(() => Source().GetPageAsync(new AdsPageQuery("abc123", null, "ar"), Ct));
    }

    [Fact]
    public async Task AdsTxtKeepsItsTypeAndCaching()
    {
        _gateway.Answer(HttpStatusCode.OK, "google.com, pub-1, DIRECT, f08c47fec0942fa0\n", "text/plain", "public, max-age=60");

        var file = (await Source().GetAdsTxtAsync(Ct))!;

        _gateway.Requests.ShouldHaveSingleItem().RequestUri!.AbsoluteUri.ShouldBe("http://gateway.test/api/ads/public/ads.txt");
        file.Status.ShouldBe(200);
        file.Body.ShouldBe("google.com, pub-1, DIRECT, f08c47fec0942fa0\n");
        file.ContentType.ShouldBe("text/plain; charset=utf-8");
        file.CacheControl.ShouldBe("public, max-age=60");
    }

    [Fact]
    public async Task AdsTxtsNotFoundProblemIsKept()
    {
        _gateway.Answer(HttpStatusCode.NotFound, "{}", "application/problem+json");

        (await Source().GetAdsTxtAsync(Ct))!.Status.ShouldBe(404);
    }
}
