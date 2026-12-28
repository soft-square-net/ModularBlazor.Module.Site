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

    [Fact]
    public async Task AForwardedCallKeepsItsMethodHeadersBodyAndTheAnswersCaching()
    {
        _gateway.Answer(HttpStatusCode.OK, """{"floorProvider":"ads-server"}""", cacheControl: "public, max-age=300");

        var reply = (await Source().ForwardAsync(new AdsForward("GET", AdsForward.Floors, new Dictionary<string, string> { ["CF-IPCountry"] = "SA" }), Ct))!;

        var request = _gateway.Requests.ShouldHaveSingleItem();
        request.Method.ShouldBe(HttpMethod.Get);
        request.RequestUri!.AbsoluteUri.ShouldBe("http://gateway.test/api/ads/public/floors");
        request.Headers.GetValues("CF-IPCountry").ShouldBe(["SA"]);
        request.Headers.GetValues("X-Tenant").ShouldBe(["acme"]);
        (reply.Status, reply.CacheControl).ShouldBe((200, "public, max-age=300"));
        System.Text.Encoding.UTF8.GetString(reply.Body).ShouldBe("""{"floorProvider":"ads-server"}""");

        _gateway.Requests.Clear();
        await Source().ForwardAsync(new AdsForward("POST", AdsForward.Analytics, new Dictionary<string, string>(), "{}"u8.ToArray()), Ct);
        var post = _gateway.Requests.ShouldHaveSingleItem();
        post.Method.ShouldBe(HttpMethod.Post);
        post.Content!.Headers.ContentType!.MediaType.ShouldBe("application/json");
    }

    [Fact]
    public async Task AForwardedCallToAnAbsentAdsServerIsNullAndAFailureThrows()
    {
        var call = new AdsForward("GET", AdsForward.Floors, new Dictionary<string, string>());
        _gateway.Answer(HttpStatusCode.Unauthorized, "");
        (await Source().ForwardAsync(call, Ct)).ShouldBeNull();
        _gateway.Answer(HttpStatusCode.NotFound, "", "text/plain");
        (await Source().ForwardAsync(call, Ct)).ShouldBeNull();
        _gateway.Answer(HttpStatusCode.NotFound, """{"detail":"off"}""", "application/problem+json");
        (await Source().ForwardAsync(call, Ct))!.Status.ShouldBe(404);
        _gateway.Answer(HttpStatusCode.InternalServerError, "");
        await Should.ThrowAsync<SiteSourceException>(() => Source().ForwardAsync(call, Ct));
        await Should.ThrowAsync<ArgumentException>(() => Source().ForwardAsync(new AdsForward("GET", "settings", new Dictionary<string, string>()), Ct));
    }

    [Fact]
    public async Task APictureKeepsItsBytesAndTypeAndAPathThatIsNotAnIdIsRefused()
    {
        byte[] bytes = [0x89, 0x50, 0x00, 0xFF, 0x80];
        var gateway = new Scripted(_ => Bytes(bytes, "image/png"));

        var reply = (await Source(gateway).ForwardAsync(new AdsForward("GET", AdsForward.Media(42), new Dictionary<string, string>()), Ct))!;

        reply.Body.ShouldBe(bytes);
        reply.ContentType.ShouldBe("image/png");
        reply.Status.ShouldBe(200);
        gateway.Requests.ShouldHaveSingleItem().RequestUri!.AbsoluteUri.ShouldBe("http://gateway.test/api/ads/public/media/42");
        foreach (var path in new[] { "media/", "media/0", "media/01", "media/-1", "media/1x", "media/1/2", "media/1234567890", "media/../floors", "Media/1" })
            await Should.ThrowAsync<ArgumentException>(() => Source(gateway).ForwardAsync(new AdsForward("GET", path, new Dictionary<string, string>()), Ct));
        Should.Throw<ArgumentOutOfRangeException>(() => AdsForward.Media(0));
    }

    [Fact]
    public async Task ARedirectIsFollowedOnlyWithinTheGatewayAndOtherwiseAnswers502()
    {
        var gateway = new Scripted(r => r.RequestUri!.AbsolutePath switch
        {
            "/api/ads/public/media/1" => Redirect("/api/storage/public/a.png"),
            "/api/ads/public/media/2" => Redirect("http://gateway.test:8080/a.png"),
            "/api/ads/public/media/3" => Redirect("https://gateway.test/a.png"),
            "/api/ads/public/media/4" => Redirect("http://other.test/a.png"),
            "/api/ads/public/media/5" => Redirect("/api/ads/public/media/5"),
            "/api/ads/public/house" => Redirect("/api/ads/public/house"),
            "/api/storage/public/a.png" => Bytes([1, 2, 3], "image/gif"),
            _ => new HttpResponseMessage(HttpStatusCode.InternalServerError)
        });
        var none = new Dictionary<string, string>();

        var followed = (await Source(gateway).ForwardAsync(new AdsForward("GET", "media/1", none), Ct))!;
        (followed.Status, followed.ContentType).ShouldBe((200, "image/gif"));
        followed.Body.ShouldBe([1, 2, 3]);
        gateway.Requests.Select(r => r.Headers.GetValues("X-Tenant").Single()).ShouldAllBe(t => t == "acme");

        foreach (var path in new[] { "media/2", "media/3", "media/4", "media/5" })
            (await Source(gateway).ForwardAsync(new AdsForward("GET", path, none), Ct))!.Status.ShouldBe(502);
        (await Source(gateway).ForwardAsync(new AdsForward("POST", AdsForward.House, none, "{}"u8.ToArray()), Ct))!.Status.ShouldBe(502);
        gateway.Requests.ShouldNotContain(r => r.RequestUri!.Host != "gateway.test" || r.RequestUri.Port != 80);
    }

    [Fact]
    public async Task APictureStorageKeepsElsewhereIsARedirectForTheReader()
    {
        const string signed = "https://bucket.s3.test/hot/a%20b?X-Amz-Expires=300&X-Amz-Signature=a%2Fb%2Bc";
        var gateway = new Scripted(r => r.RequestUri!.AbsolutePath switch
        {
            "/api/ads/public/media/1" => Redirect("/api/storage/public/a.png"),
            "/api/ads/public/media/2" => Redirect("/api/storage/public/b.png"),
            "/api/ads/public/media/3" => Redirect("/api/storage/public/c.png"),
            "/api/ads/public/media/4" => Redirect("/api/storage/public/d.png"),
            "/api/ads/public/media/5" => Redirect("/api/content/a.png"),
            "/api/ads/public/floors" => Redirect("/api/storage/public/a.png"),
            "/api/storage/public/a.png" => Cached(Redirect(signed)),
            "/api/storage/public/b.png" => Redirect(signed),
            "/api/storage/public/c.png" => Redirect("ftp://bucket.s3.test/a"),
            "/api/storage/public/d.png" => Redirect("https://user:secret@bucket.s3.test/a"),
            "/api/content/a.png" => Redirect(signed),
            _ => new HttpResponseMessage(HttpStatusCode.InternalServerError)
        });
        var none = new Dictionary<string, string>();

        var reply = (await Source(gateway).ForwardAsync(new AdsForward("GET", "media/1", none), Ct))!;
        (reply.Status, reply.Location, reply.CacheControl).ShouldBe((302, signed, "public, max-age=60"));
        reply.Body.ShouldBeEmpty();
        (await Source(gateway).ForwardAsync(new AdsForward("GET", "media/2", none), Ct))!.CacheControl.ShouldBe("no-store");

        foreach (var path in new[] { "media/3", "media/4", "media/5", AdsForward.Floors })
        {
            var refused = (await Source(gateway).ForwardAsync(new AdsForward("GET", path, none), Ct))!;
            (refused.Status, refused.Location).ShouldBe((502, null), path);
        }
        gateway.Requests.ShouldAllBe(r => r.RequestUri!.Host == "gateway.test"); // the store is never asked by the site
    }

    private static HttpResponseMessage Cached(HttpResponseMessage response)
    {
        response.Headers.CacheControl = System.Net.Http.Headers.CacheControlHeaderValue.Parse("public, max-age=60");
        return response;
    }

    private static HttpResponseMessage Redirect(string location) =>
        new(HttpStatusCode.Found) { Headers = { Location = new Uri(location, UriKind.RelativeOrAbsolute) } };

    private static HttpResponseMessage Bytes(byte[] bytes, string type)
    {
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(type);
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
    }

    private sealed class Scripted(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request);
            var response = answer(request);
            response.RequestMessage = request;
            return Task.FromResult(response);
        }
    }

    private static AdsSiteSource Source(HttpMessageHandler gateway) =>
        new(new SiteHttpClient(gateway, TimeSpan.FromSeconds(5)), new TestTenant("acme"),
            new ContentSiteSourceTests.Monitor(new SiteOptions { ApiBaseUrl = "http://gateway.test" }));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private AdsSiteSource Source() =>
        new(new SiteHttpClient(_gateway, TimeSpan.FromSeconds(5)), new TestTenant("acme"),
            new ContentSiteSourceTests.Monitor(new SiteOptions { ApiBaseUrl = "http://gateway.test" }));

    [Fact]
    public void ThePrebidServersOriginIsTakenFromTheConfig()
    {
        AdsPage.Parse("""{"enabled":true,"slots":[],"prebid":{"pbsUrl":"http://localhost:5100/"}}""").PbsOrigin.ShouldBe("http://localhost:5100");
        AdsPage.Parse("""{"enabled":true,"slots":[],"prebid":{"pbsUrl":"https://pbs.example.com"}}""").PbsOrigin.ShouldBe("https://pbs.example.com");
        AdsPage.Parse("""{"enabled":true,"slots":[],"prebid":{"pbsUrl":"javascript:alert(1)"}}""").PbsOrigin.ShouldBeNull();
        AdsPage.Parse("""{"enabled":true,"slots":[],"prebid":{"pbsUrl":"https://u:p@pbs.example.com"}}""").PbsOrigin.ShouldBeNull();
        AdsPage.Parse("""{"enabled":true,"slots":[]}""").PbsOrigin.ShouldBeNull();
    }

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
        page.Slots.ShouldBe([new AdsSlot("top", "top-banner", null, false, new AdsReserve(100, 250)), new AdsSlot("in-1", "in-article", 3), new AdsSlot("anchor", "mobile-anchor", null)]);
        page.CmpPublisherId.ShouldBe("pub-1234567890123456");
        // The whole config for the plugin, the label escaped (no character of it can end the script block).
        page.Config.ShouldContain("\"reserve\":{\"mobile\":100,\"desktop\":250}");
        page.Config.ShouldNotContain("إعلان");
        page.Config.ShouldNotContain("<");
    }

    [Fact]
    public async Task PlacedSlotsAreAskedForOneValueEach()
    {
        _gateway.Answer(HttpStatusCode.OK, Config);

        await Source().GetPageAsync(new AdsPageQuery("abc123", "34", "ar", ["top-banner@ad-slot-1", "in-article@ad-slot-2~3"]), Ct);

        _gateway.Requests.ShouldHaveSingleItem().RequestUri!.AbsoluteUri
            .ShouldBe("http://gateway.test/api/ads/public/page?post=abc123&section=34&lang=ar&placed=top-banner%40ad-slot-1&placed=in-article%40ad-slot-2~3");
    }

    [Fact]
    public async Task APageWithoutASectionIsAskedWithoutOne()
    {
        _gateway.Answer(HttpStatusCode.OK, Config);

        await Source().GetPageAsync(new AdsPageQuery("abc123", null, "en"), Ct);

        _gateway.Requests.ShouldHaveSingleItem().RequestUri!.PathAndQuery.ShouldBe("/api/ads/public/page?post=abc123&lang=en");
    }

    [Fact]
    public async Task TheTagsAreRepeatedEncodedQueryValues()
    {
        _gateway.Answer(HttpStatusCode.OK, Config);

        await Source().GetPageAsync(new AdsPageQuery("abc123", "34", "ar") { Tags = ["القاهرة", "Metro & Co", "a+b"] }, Ct);

        _gateway.Requests.ShouldHaveSingleItem().RequestUri!.AbsoluteUri.ShouldBe(
            "http://gateway.test/api/ads/public/page?post=abc123&section=34&lang=ar"
            + "&tags=%D8%A7%D9%84%D9%82%D8%A7%D9%87%D8%B1%D8%A9&tags=Metro%20%26%20Co&tags=a%2Bb");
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
