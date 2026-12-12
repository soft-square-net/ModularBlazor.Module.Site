using System.Text.Json.Nodes;
using soft.square.net.WebApi.Modules.Site.UseCases;
using soft.square.net.WebApi.Modules.Site.UseCases.Ads;
using soft.square.net.WebApi.Modules.Site.UseCases.Formats;
using soft.square.net.WebApi.Modules.Site.UseCases.Pages;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;

namespace soft.square.net.WebApi.Modules.Site.UnitTests.Pages;

/// <summary>Display ads on post pages: the config, the consent tag and plugin in the head, the slots, the policy, failing open.</summary>
public sealed class AdsInjectionTests
{
    private const string Plugin = "<script type=\"module\" src=\"/_content/soft.square.net.UI.MudTail/js/plugins/mudtail.ads.site.js\"></script>";
    private static readonly string Top = AdsInjection.Slot("top");
    private static readonly string Anchor = AdsInjection.Slot("anchor");

    private readonly FakeSource _source = new();
    private readonly FakeAds _ads = new() { Page = AdsPage.Parse(Config()) };
    private readonly TestClock _clock = new();
    private readonly AdsMemory _memory = new();

    private Task<SiteResponse> Get(string path = "news/a-headline", SiteOptions? options = null, ISiteFormats? formats = null) =>
        Samples.Pages(_source, ads: _ads, adsMemory: _memory, clock: _clock, options: options, formats: formats)
            .GetAsync(new SiteRequest(path, BaseUrl: "https://news.example") { Host = "news.example" }, TestContext.Current.CancellationToken);

    /// <summary>The contract's example: a top banner, in-article slots after paragraphs 3 and 6, a mobile anchor.</summary>
    private static string Config(bool enabled = true, string publisherId = "ca-pub-1234567890123456", int[]? after = null) =>
        new JsonObject
        {
            ["enabled"] = enabled,
            ["gpt"] = new JsonObject { ["networkCode"] = "1234567", ["lazy"] = new JsonObject { ["fetchMarginPercent"] = 200, ["renderMarginPercent"] = 100 } },
            ["cmp"] = new JsonObject { ["kind"] = "google", ["publisherId"] = publisherId },
            ["label"] = new JsonObject { ["ar"] = "إعلان", ["en"] = "Advertisement" },
            ["targeting"] = new JsonObject { ["section"] = "sports", ["lang"] = "en", ["post"] = "p1" },
            ["slots"] = new JsonArray([
                Slot("top", "top-banner"),
                .. (after ?? [3, 6]).Select((n, i) => Slot($"in-{i + 1}", "in-article", n)),
                Slot("anchor", "mobile-anchor")])
        }.ToJsonString();

    private static JsonObject Slot(string id, string type, int? after = null)
    {
        var slot = new JsonObject
        {
            ["id"] = id, ["type"] = type, ["adUnit"] = "/1234567/site/sports/" + id,
            ["sizes"] = new JsonArray(new JsonObject { ["minWidth"] = 0, ["sizes"] = new JsonArray(new JsonArray(320, 50)) })
        };
        if (after is not null) slot["after"] = after;
        return slot;
    }

    /// <summary>A post whose body has <paramref name="paragraphs"/> paragraphs, P1 … Pn.</summary>
    private SitePost Publish(int paragraphs = 8, string? category = "12-34")
    {
        var body = string.Concat(Enumerable.Range(1, paragraphs).Select(n => $"<p>P{n}</p>"));
        return _source.Publish(Samples.Post(document: new
        {
            schemaId = "post.news",
            content = new { headline = "A headline", description = "In short.", body },
            children = Array.Empty<object>()
        }) with { CategoryId = category });
    }

    [Fact]
    public void ThePolicyNamesPrebidServersOriginInConnectSrcOnlyWhenThereIsOne()
    {
        AdsInjection.Csp(null, "n").ShouldNotContain("5100");
        AdsInjection.Csp(null, "n", "http://localhost:5100").ShouldContain("connect-src 'self' https: http://localhost:5100;");
    }

    [Fact]
    public async Task TheSitesOwnPageGetsTheConfigConsentTagPluginAndSlots()
    {
        Publish();

        var page = await Get();

        var head = page.Body[..page.Body.IndexOf("</head>", StringComparison.Ordinal)];
        head.ShouldContain("<script nonce=\"" + NonceOf(page) + "\" type=\"application/json\" id=\"mud-ads-config\">{\"enabled\":true,\"gpt\":{\"networkCode\":\"1234567\"");
        var nonce = NonceOf(page);
        head.ShouldContain("<script nonce=\"" + nonce + "\" async src=\"https://fundingchoicesmessages.google.com/i/pub-1234567890123456?ers=1\"></script>");
        head.ShouldContain(Plugin.Replace("<script", "<script nonce=\"" + nonce + "\""));
        page.Body.ShouldContain("<h1>A headline</h1>" + Top);
        page.Body.ShouldContain("<p>P3</p>" + AdsInjection.Slot("in-1") + "<p>P4</p>");
        page.Body.ShouldContain("<p>P6</p>" + AdsInjection.Slot("in-2") + "<p>P7</p>");
        page.Body.ShouldContain(Anchor + "</body>");
        page.ContentSecurityPolicy.ShouldBe(AdsInjection.Csp(null, nonce));
    }

    /// <summary>The nonce of the page's policy (every script of the page carries it).</summary>
    private static string NonceOf(SiteResponse page) =>
        System.Text.RegularExpressions.Regex.Match(page.ContentSecurityPolicy!, "'nonce-([A-Za-z0-9+/=]+)'").Groups[1].Value;

    [Fact]
    public async Task EveryScriptOfTheSitesOwnPageCarriesTheResponsesNonce()
    {
        Publish();
        var options = new SiteOptions { CacheSeconds = 0 };
        var formats = new FixedFormats(SiteFormats.Of(SiteFormats.Measure, 10, ["full", "full-skim"]));

        var first = await Get(options: options, formats: formats);
        var second = await Get(options: options, formats: formats);

        var nonce = NonceOf(first);
        nonce.Length.ShouldBe(24);
        NonceOf(second).ShouldNotBe(nonce);
        var scripts = System.Text.RegularExpressions.Regex.Matches(first.Body, "<script[^>]*>").Select(m => m.Value).ToList();
        scripts.Count.ShouldBeGreaterThan(3);
        scripts.ShouldAllBe(tag => tag.Contains("nonce=\"" + nonce + "\""));
    }

    [Fact]
    public async Task TheAdsServerIsAskedForTheTagsTheDesignedPageLinksTo()
    {
        var post = Publish(category: "12-34");
        _source.Views[(post.PublicId, SiteView.Page)] = "<html><head></head><body><article><h1>T</h1>"
            + "<p><a href=\"/tags/metro\" class=\"keyword-link\" data-concept-id=\"1\">Metro</a> and "
            + "<a class=\"keyword-link\" href=\"/tags/cairo\"><b>Cairo</b> &amp; Giza</a> and "
            + "<a href=\"/tags/metro\" class=\"keyword-link\">metro</a> and "
            + "<a href=\"https://www.wikidata.org/wiki/Q1\" class=\"keyword-link\">Wikidata</a> and "
            + "<a href=\"/tags/plain\">not a keyword</a> and <a href=\"/tags/النيل\" class=\"keyword-link\">النيل</a></p></article></body></html>";

        await Get();

        _ads.Queries.ShouldHaveSingleItem().Tags.ShouldBe(["Metro", "Cairo & Giza", "النيل"]);
    }

    [Fact]
    public async Task APageWithoutKeywordLinksAsksWithoutTags()
    {
        Publish();

        await Get();

        _ads.Queries.ShouldHaveSingleItem().Tags.ShouldBeEmpty();
    }

    [Fact]
    public async Task TheAdsServerIsAskedForThePostItsSectionAndLanguage()
    {
        Publish(category: "12-34");

        await Get();

        var query = _ads.Queries.ShouldHaveSingleItem();
        (query.PublicId, query.Section, query.Language).ShouldBe(("p1", "34", "en"));
        query.Tags.ShouldBeEmpty();
    }

    [Fact]
    public async Task TheConfigCannotEndItsScriptBlock()
    {
        Publish();
        var config = JsonNode.Parse(Config())!.AsObject();
        config["label"]!["en"] = "</script><script>alert(1)</script>&";
        _ads.Page = AdsPage.Parse(config.ToJsonString());

        var page = await Get();

        page.Body.ShouldNotContain("alert(1)</script>");
        page.Body.ShouldContain("\\u003C/script\\u003E");
    }

    [Theory]
    [InlineData(3, new[] { 3 })] // three paragraphs: never after the last
    [InlineData(4, new[] { 3, 6 })]
    [InlineData(7, new[] { 3, 6 })]
    public async Task InArticleSlotsAreNeverAfterTheLastParagraph(int paragraphs, int[] after)
    {
        Publish(paragraphs);
        _ads.Page = AdsPage.Parse(Config(after: after));

        var page = await Get();

        for (var i = 0; i < after.Length; i++)
            if (after[i] < paragraphs) page.Body.ShouldContain($"<p>P{after[i]}</p>" + AdsInjection.Slot($"in-{i + 1}"));
            else page.Body.ShouldNotContain(AdsInjection.Slot($"in-{i + 1}"));
        page.Body.ShouldNotContain($"<p>P{paragraphs}</p><div class=\"mud-ad\"");
    }

    [Fact]
    public async Task TheDateLineAndSummaryAreNotParagraphsOfTheArticle()
    {
        Publish(2);
        _ads.Page = AdsPage.Parse(Config(after: [1]));

        var page = await Get();

        page.Body.ShouldContain("<p>P1</p>" + AdsInjection.Slot("in-1") + "<p>P2</p>");
    }

    [Fact]
    public async Task ADesignedPageGetsTheTopBannerAfterItsBreadcrumbsAndNoPolicy()
    {
        var post = Publish();
        _source.Views[(post.PublicId, SiteView.Page)] =
            "<!doctype html><html><head><title>t</title></head><body><article><h1>T</h1><p>1</p><p>2</p><p>3</p><p>4</p></article></body></html>";

        var page = await Get();

        page.Body.ShouldContain("</nav>" + Top + "<article>");
        page.Body.ShouldContain("<p>3</p>" + AdsInjection.Slot("in-1") + "<p>4</p>");
        page.Body.ShouldContain(Anchor + "</body>");
        page.Body.ShouldContain(Plugin + "</head>");
        page.ContentSecurityPolicy.ShouldBeNull();
    }

    [Fact]
    public async Task ADesignedPagesPropertyLinesAreNotParagraphsOfTheStory()
    {
        var post = Publish();
        // The summary, byline and date are <p data-mb-prop="…"> lines of the designed page; "after paragraph 3" means the story's.
        _source.Views[(post.PublicId, SiteView.Page)] =
            "<!doctype html><html><head><title>t</title></head><body><article><h1>T</h1><p data-mb-prop=\"description\">d</p>"
            + "<p data-mb-prop=\"author\">a</p><p data-mb-prop=\"datePublished\">t</p>"
            + "<div data-mb-block=\"block.paragraph\"><p>1</p><p>2</p><p>3</p><p>4</p></div></article></body></html>";

        var page = await Get();

        page.Body.ShouldContain("<p>3</p>" + AdsInjection.Slot("in-1") + "<p>4</p>");
        page.Body.ShouldNotContain("<p data-mb-prop=\"datePublished\">t</p>" + AdsInjection.Slot("in-1"));
    }

    [Fact]
    public async Task ADesignedPageWithoutAnArticleGetsNoInArticleSlots()
    {
        var post = Publish();
        _source.Views[(post.PublicId, SiteView.Page)] = "<html><head></head><body><p>1</p><p>2</p><p>3</p><p>4</p></body></html>";

        var page = await Get();

        page.Body.ShouldNotContain("data-ad-id=\"in-");
        page.Body.ShouldContain(Top);
    }

    [Fact]
    public async Task TheAmpPageHasNoAds()
    {
        _source.Publish(Samples.Post(title: "Hello", path: "/en/news/hello", language: "en"));
        var seo = new FakeSeo { Settings = Samples.SeoSettings(amp: true) };

        var page = await Samples.Pages(_source, seo: seo, ads: _ads)
            .GetAsync(new SiteRequest("amp/en/news/hello", BaseUrl: "https://news.example"), TestContext.Current.CancellationToken);

        page.Status.ShouldBe(200);
        page.Body.ShouldNotContain("mud-ad");
        page.ContentSecurityPolicy.ShouldBe(DefaultTemplate.AmpCsp);
        _ads.Queries.ShouldBeEmpty();
    }

    [Fact]
    public async Task APageTheAdsServerTurnedOffIsUnchanged()
    {
        Publish();
        _ads.Page = AdsPage.None;

        var page = await Get();

        page.Body.ShouldNotContain("mud-ad");
        page.ContentSecurityPolicy.ShouldBe(DefaultTemplate.PageCsp);
    }

    [Fact]
    public async Task AConfigSayingDisabledIsNoAds()
    {
        Publish();
        _ads.Page = AdsPage.Parse(Config(enabled: false));

        var page = await Get();

        page.Body.ShouldNotContain("mud-ad");
        page.ContentSecurityPolicy.ShouldBe(DefaultTemplate.PageCsp);
    }

    [Fact]
    public async Task WithoutTheAdsServerThePageIsUnchanged()
    {
        Publish();
        _ads.Page = null;

        var page = await Get();

        page.Status.ShouldBe(200);
        page.Body.ShouldNotContain("mud-ad");
        page.ContentSecurityPolicy.ShouldBe(DefaultTemplate.PageCsp);
    }

    [Fact]
    public async Task HostSettingsCanTurnAdsOffEverywhere()
    {
        Publish();

        var page = await Get(options: new SiteOptions { CacheSeconds = 0, Ads = { Enabled = false } });

        page.Body.ShouldNotContain("mud-ad");
        _ads.Queries.ShouldBeEmpty();
    }

    [Fact]
    public async Task AFailingAdsServerIsNoAdsNeverAFailedPage()
    {
        Publish();
        _ads.Failure = new SiteSourceException("The Ads Server answered 500.");

        var page = await Get();

        page.Status.ShouldBe(200);
        page.Body.ShouldNotContain("mud-ad");
        page.ContentSecurityPolicy.ShouldBe(DefaultTemplate.PageCsp);
    }

    [Fact]
    public async Task AnUnexpectedErrorOfTheAdsServerIsNoAdsToo()
    {
        Publish();
        _ads.Failure = new InvalidOperationException("boom");

        (await Get()).Status.ShouldBe(200);
    }

    [Fact]
    public async Task AfterAFailureTheLastAnswerIsUsedAndTheServerIsLeftAlone()
    {
        Publish();
        await Get();
        _ads.Failure = new SiteSourceException("The Ads Server could not be reached.");

        var failed = await Get();
        var meanwhile = await Get();

        failed.Body.ShouldContain(Top);
        meanwhile.Body.ShouldContain(Top);
        _ads.Queries.Count.ShouldBe(2);

        _clock.Advance(AdsMemory.RetryAfter + TimeSpan.FromSeconds(1));
        _ads.Failure = null;
        _ads.Page = AdsPage.None;
        (await Get()).Body.ShouldNotContain("mud-ad");
        _ads.Queries.Count.ShouldBe(3);
    }

    [Fact]
    public async Task TheReaderFormatChooserKeepsItsBeaconInTheWidenedPolicy()
    {
        Publish();
        var options = new SiteOptions { CacheSeconds = 0 };
        options.Formats.BeaconUrl = "https://readers.example/v1/formats/beacon";
        var formats = new FixedFormats(SiteFormats.Of(SiteFormats.Measure, 10, ["full", "full-skim"]));

        var page = await Get(options: options, formats: formats);

        page.ContentSecurityPolicy.ShouldBe(AdsInjection.Csp(new Uri("https://readers.example/v1/formats/beacon"), NonceOf(page)));
        page.ContentSecurityPolicy.ShouldContain("connect-src 'self' https: https://readers.example;");
        page.Body.ShouldContain("id=\"site-formats\"");
        page.Body.ShouldContain("/site-formats.js");
    }

    [Fact]
    public void TheAdsPolicyIsTheStrictNonceBasedOneGptSupports()
    {
        var csp = AdsInjection.Csp(null, "abc");

        csp.ShouldContain("script-src 'nonce-abc' 'strict-dynamic' 'unsafe-inline' 'unsafe-eval' https:;");
        csp.ShouldContain("object-src 'none'");
        csp.ShouldContain("base-uri 'none'");
        csp.ShouldContain("connect-src 'self' https:;");
        csp.ShouldContain("frame-src https:;");
        csp.ShouldContain("img-src 'self' https: data:");
        csp.ShouldContain("style-src 'self' 'unsafe-inline'");
        csp.ShouldContain("frame-ancestors 'self'");
    }

    [Theory]
    [InlineData("https://cdn.example/ads.js")]
    [InlineData("//cdn.example/ads.js")]
    [InlineData("/x\"onload=\"alert(1)")]
    public async Task APluginAddressOffTheSiteIsNotUsed(string url)
    {
        Publish();

        var page = await Get(options: new SiteOptions { CacheSeconds = 0, Ads = { PluginUrl = url } });

        page.Body.ShouldContain("type=\"module\" src=\"/_content/soft.square.net.UI.MudTail/js/plugins/mudtail.ads.site.js\"></script>");
        page.Body.ShouldNotContain("cdn.example");
        page.Body.ShouldNotContain("alert(1)");
    }

    [Fact]
    public void SlotsWithUnsafeIdsAndConsentWithoutAPublisherAreLeftOut()
    {
        var config = JsonNode.Parse(Config(publisherId: "not-a-publisher"))!.AsObject();
        config["slots"]!.AsArray().Add(Slot("bad\" id", "top-banner"));

        var ads = AdsPage.Parse(config.ToJsonString());

        ads.Slots.Select(s => s.Id).ShouldBe(["top", "in-1", "in-2", "anchor"]);
        ads.CmpPublisherId.ShouldBeNull();
        AdsInjection.Apply("<html><head></head><body></body></html>", ads, designed: true, null)
            .ShouldNotContain("fundingchoicesmessages");
    }
}
