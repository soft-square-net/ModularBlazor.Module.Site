using System.Text.Json.Nodes;
using soft.square.net.WebApi.Modules.Site.UseCases;
using soft.square.net.WebApi.Modules.Site.UseCases.Ads;
using soft.square.net.WebApi.Modules.Site.UseCases.Pages;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;

namespace soft.square.net.WebApi.Modules.Site.UnitTests.Pages;

/// <summary>
/// A designed page's ad markers (ContentDesigner's Ad slot block): found, asked for with <c>placed=</c>, written as placeholders
/// with reserved room, removed when the Ads Server does not accept them or the page has no ads. The marker strings are the
/// ones ContentDesigner's renderer writes (<c>AdSlotView.razor</c>: contract attributes first, the design's attributes after).
/// </summary>
public sealed class AdsMarkersTests
{
    // The renderer's output for a top banner, an in-article slot after paragraph 2 and a rail hidden on phones.
    private const string TopMarker = "<div class=\"cd-ad\" data-ad-slot=\"top-banner\" data-ad-kind=\"top-banner\" data-ad-place=\"ad-slot-1\" data-block-type=\"ad-slot\" data-mb-template=\"ad-slot\"></div>";
    private const string InMarker = "<div class=\"cd-ad\" data-ad-slot=\"in-article\" data-ad-kind=\"in-article\" data-ad-place=\"ad-slot-2\" data-ad-after=\"2\" data-block-type=\"ad-slot\" data-mb-template=\"ad-slot\"></div>";
    private const string RailMarker = "<div class=\"cd-ad\" data-ad-slot=\"rail\" data-ad-kind=\"rail\" data-ad-place=\"ad-slot-3\" data-block-type=\"ad-slot\" data-mb-template=\"ad-slot\" data-mb-hidden=\"true\" data-mb-span=\"4\"></div>";

    private const string Design =
        "<!doctype html><html><head><title>t</title></head><body><article><h1>T</h1>" + TopMarker
        + "<p>1</p><p>2</p><p>3</p><p>4</p>" + InMarker + "</article><aside>" + RailMarker + "</aside></body></html>";

    private readonly FakeSource _source = new();
    private readonly FakeAds _ads = new();
    private readonly TestClock _clock = new();
    private readonly AdsMemory _memory = new();

    private static JsonObject Slot(string id, string type, int? after = null, bool placed = true, int mobile = 100, int desktop = 250)
    {
        var slot = new JsonObject
        {
            ["id"] = id, ["type"] = type, ["adUnit"] = "/1234567/site/" + id,
            ["sizes"] = new JsonArray(new JsonObject { ["minWidth"] = 0, ["sizes"] = new JsonArray(new JsonArray(320, 50)) }),
            ["reserve"] = new JsonObject { ["mobile"] = mobile, ["desktop"] = desktop }
        };
        if (after is not null) slot["after"] = after;
        if (placed) slot["placed"] = true;
        return slot;
    }

    private static AdsPage Config(IEnumerable<JsonObject> slots, JsonArray? rejected = null)
    {
        var config = new JsonObject
        {
            ["enabled"] = true,
            ["gpt"] = new JsonObject { ["networkCode"] = "1234567", ["lazy"] = new JsonObject { ["fetchMarginPercent"] = 200, ["renderMarginPercent"] = 100 } },
            ["cmp"] = new JsonObject { ["kind"] = "none" },
            ["slots"] = new JsonArray(slots.ToArray<JsonNode?>())
        };
        if (rejected is not null) config["rejected"] = rejected;
        return AdsPage.Parse(config.ToJsonString());
    }

    private async Task<SiteResponse> Get(string html = Design, SiteOptions? options = null)
    {
        var post = _source.Publish(Samples.Post(document: new
        {
            schemaId = "post.news", content = new { headline = "A headline", description = "In short.", body = "<p>x</p>" }, children = Array.Empty<object>()
        }) with { CategoryId = "12-34" });
        _source.Views[(post.PublicId, SiteView.Page)] = html;
        return await Samples.Pages(_source, ads: _ads, adsMemory: _memory, clock: _clock, options: options)
            .GetAsync(new SiteRequest("news/a-headline", BaseUrl: "https://news.example") { Host = "news.example" }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public void TheMarkersBecomeThePlacedValuesInDocumentOrder()
    {
        AdsMarkers.Placed(Design).ShouldBe(["top-banner@ad-slot-1", "in-article@ad-slot-2~2", "rail@ad-slot-3"]);
    }

    [Fact]
    public void ADuplicatePlaceKeepsTheFirstAndBadValuesAndMoreThanTwelveAreLeftOut()
    {
        var html = TopMarker + TopMarker.Replace("top-banner\" data-ad-kind", "rail\" data-ad-kind")
                   + "<div data-ad-slot=\"bad code\" data-ad-place=\"p1\"></div><div data-ad-slot=\"rail\" data-ad-place=\"p;2\"></div>"
                   + string.Concat(Enumerable.Range(1, 14).Select(n => $"<div data-ad-slot=\"rail\" data-ad-kind=\"rail\" data-ad-place=\"x{n}\"></div>"));

        var placed = AdsMarkers.Placed(html);

        placed.Count.ShouldBe(12);
        placed[0].ShouldBe("top-banner@ad-slot-1");
        placed.Skip(1).ShouldAllBe(p => p.StartsWith("rail@x"));
    }

    [Fact]
    public void AfterCountsOnlyForInArticleAndOnlyFromOneToFifty()
    {
        AdsMarkers.Placed("<div data-ad-slot=\"rail\" data-ad-kind=\"rail\" data-ad-place=\"a\" data-ad-after=\"3\"></div>").ShouldBe(["rail@a"]);
        AdsMarkers.Placed("<div data-ad-slot=\"in-article\" data-ad-kind=\"in-article\" data-ad-place=\"a\" data-ad-after=\"51\"></div>").ShouldBe(["in-article@a"]);
        AdsMarkers.Placed("<div data-ad-slot=\"in-article\" data-ad-kind=\"in-article\" data-ad-place=\"a\" data-ad-after=\"50\"></div>").ShouldBe(["in-article@a~50"]);
    }

    [Fact]
    public async Task TheAdsServerIsAskedWithThePlacedListAndTheMarkersBecomePlaceholdersWithRoom()
    {
        _ads.Page = Config([Slot("ad-slot-1", "top-banner"), Slot("ad-slot-2", "in-article", 2), Slot("ad-slot-3", "rail", mobile: 0, desktop: 600)]);

        var page = await Get();

        _ads.Queries.ShouldHaveSingleItem().Placed.ShouldBe(["top-banner@ad-slot-1", "in-article@ad-slot-2~2", "rail@ad-slot-3"]);
        // The top banner stays where the designer put it, with the room for phones and wider screens in the first paint.
        page.Body.ShouldContain("<h1>T</h1><div class=\"mud-ad\" data-mud=\"ad-slot\" data-ad-id=\"ad-slot-1\" style=\"--mud-ad-reserve-m:100px;--mud-ad-reserve-d:250px\" data-ad-reserve=\"md\"></div><p>1</p>");
        // In-article by paragraph: after the second one, its marker gone.
        page.Body.ShouldContain("<p>2</p><div class=\"mud-ad\" data-mud=\"ad-slot\" data-ad-id=\"ad-slot-2\"");
        page.Body.ShouldContain("<p>4</p></article>");
        // The rail keeps the design's own attributes (hidden, span) and has room on wide screens only.
        page.Body.ShouldContain("<aside><div class=\"mud-ad\" data-mud=\"ad-slot\" data-ad-id=\"ad-slot-3\" style=\"--mud-ad-reserve-m:0px;--mud-ad-reserve-d:600px\" data-ad-reserve=\"d\" data-mb-hidden=\"true\" data-mb-span=\"4\"></div></aside>");
        page.Body.ShouldNotContain("data-ad-slot");
        page.Body.ShouldNotContain("cd-ad");
        page.Body.ShouldContain("<style>" + AdsInjection.ReserveCss + "</style>");
    }

    [Fact]
    public async Task TheDesignWinsPerKindAndOtherKindsStillFollowTheRules()
    {
        // A server that sent a rule banner too (an older one): the placed kind wins; the rule's anchor still goes in.
        _ads.Page = Config([Slot("top", "top-banner", placed: false), Slot("anchor", "mobile-anchor", placed: false), Slot("ad-slot-1", "top-banner")]);

        var page = await Get("<html><head></head><body>" + TopMarker + "<p>1</p></body></html>");

        page.Body.ShouldNotContain("data-ad-id=\"top\"");
        page.Body.ShouldContain("data-ad-id=\"ad-slot-1\"");
        page.Body.ShouldContain("data-ad-id=\"anchor\"");
    }

    [Fact]
    public async Task AMarkerTheAdsServerRejectedIsRemovedAndTheRulesStand()
    {
        // Placed slots rejected (unknown slot): the config has the rules' slots only.
        _ads.Page = Config([Slot("top", "top-banner", placed: false)], new JsonArray(new JsonObject { ["place"] = "ad-slot-1", ["reason"] = "unknown-slot" }));

        var page = await Get();

        page.Body.ShouldNotContain("data-ad-slot");
        page.Body.ShouldNotContain("cd-ad");
        page.Body.ShouldContain("data-ad-id=\"top\"");
        page.Body.ShouldNotContain("data-ad-id=\"ad-slot-1\"");
    }

    [Fact]
    public async Task ADuplicatePlaceIsWrittenOnce()
    {
        _ads.Page = Config([Slot("ad-slot-1", "top-banner")]);

        var page = await Get(TopMarker + "<p>1</p>" + TopMarker);

        System.Text.RegularExpressions.Regex.Matches(page.Body, "data-ad-id=\"ad-slot-1\"").Count.ShouldBe(1);
        page.Body.ShouldNotContain("data-ad-slot");
    }

    [Fact]
    public async Task AnInArticleMarkerBeyondTheParagraphsIsDroppedNotShownAtTheEnd()
    {
        _ads.Page = Config([Slot("ad-slot-2", "in-article", 4)]);

        var page = await Get("<html><head></head><body><article><p>1</p><p>2</p>" + InMarker.Replace("after=\"2\"", "after=\"4\"") + "</article></body></html>");

        page.Body.ShouldNotContain("data-ad-id=\"ad-slot-2\"");
        page.Body.ShouldNotContain("data-ad-slot");
    }

    [Fact]
    public async Task WithoutAdsEveryMarkerIsGone()
    {
        var withoutMarkers = Design.Replace(TopMarker, "").Replace(InMarker, "").Replace(RailMarker, "");
        foreach (var arrange in new Action[]
                 {
                     () => _ads.Page = AdsPage.None,                       // ads off for the post or section (the Ads Server's 404 problem)
                     () => _ads.Page = null,                               // the Ads Server is not active
                     () => { _ads.Page = null; _ads.Failure = new SiteSourceException("down"); }
                 })
        {
            arrange();
            var page = await Get();
            page.Body.ShouldNotContain("data-ad-slot");
            page.Body.ShouldNotContain("cd-ad");
            page.Body.ShouldNotContain("mud-ad");
            page.Body.ShouldNotContain("<style>.mud-ad");
            page.Body.ShouldContain("<p>1</p><p>2</p><p>3</p><p>4</p></article><aside></aside>");
        }
        _ = withoutMarkers;
    }

    [Fact]
    public async Task HostSettingsThatTurnAdsOffRemoveTheMarkersToo()
    {
        _ads.Page = Config([Slot("ad-slot-1", "top-banner")]);

        var page = await Get(options: new SiteOptions { Ads = new AdsOptions { Enabled = false } });

        page.Body.ShouldNotContain("data-ad-slot");
        _ads.Queries.ShouldBeEmpty();
    }

    [Fact]
    public async Task APageWithoutMarkersIsAskedAsToday()
    {
        _ads.Page = Config([Slot("top", "top-banner", placed: false)]);

        var page = await Get("<html><head></head><body><article><h1>T</h1><p>1</p></article></body></html>");

        _ads.Queries.ShouldHaveSingleItem().Placed.ShouldBeNull();
        page.Body.ShouldContain("</nav>" + AdsInjection.Slot("top"));
        page.Body.ShouldNotContain("--mud-ad-reserve");
    }

    [Fact]
    public async Task APageWithoutMarkersAndWithoutAdsIsUntouched()
    {
        _ads.Page = null;
        const string html = "<html><head></head><body><article><h1>T</h1><p>1</p><div class=\"x\"></div></article></body></html>";

        var page = await Get(html);

        page.Body.ShouldContain("<article><h1>T</h1><p>1</p><div class=\"x\"></div></article>");
    }

    [Fact]
    public void EveryScriptCarriesTheNonceAndThePolicyIsTheSame()
    {
        var ads = Config([Slot("ad-slot-1", "top-banner")]);

        var html = AdsInjection.Apply(Design, ads, designed: true, null, "NONCE");

        System.Text.RegularExpressions.Regex.Matches(html, "<script[^>]*>").Select(m => m.Value).ShouldAllBe(t => t.Contains("nonce=\"NONCE\""));
        // Markers add no script and the policy has no new source (the reserve style is inline, which style-src allows).
        AdsInjection.Csp(null, "NONCE").ShouldBe(AdsInjection.Csp(null, "NONCE", null));
        AdsInjection.Csp(null, "NONCE").ShouldContain("style-src 'self' 'unsafe-inline'");
    }

    [Fact]
    public void AnAnchorGetsNoFirstPaintRoomAndASlotWithoutReserveNoStyle()
    {
        AdsInjection.Slot(new AdsSlot("a", "mobile-anchor", null, true, new AdsReserve(50, 0))).ShouldBe(AdsInjection.Slot("a"));
        AdsInjection.Slot(new AdsSlot("a", "rail", null, true)).ShouldBe(AdsInjection.Slot("a"));
        AdsInjection.Slot(new AdsSlot("a", "top-banner", null, false, new AdsReserve(50, 0))).ShouldBe(AdsInjection.Slot("a"));
    }

    [Fact]
    public void PlacedReserveAndRejectionsAreReadFromTheConfig()
    {
        var page = Config([Slot("p", "rail", mobile: 0, desktop: 1500)], new JsonArray(new JsonObject { ["place"] = "q", ["reason"] = "limit" }));

        page.Slots.ShouldBe([new AdsSlot("p", "rail", null, true, new AdsReserve(0, 1000))]);
        page.Rejected.ShouldBe([new AdsRejection("q", "limit")]);
    }

    [Fact]
    public async Task TheCacheKeyIncludesThePlacedList()
    {
        _ads.Page = Config([Slot("ad-slot-1", "top-banner")]);

        // The same post, two designs (the second view has other markers): each list is its own question to the Ads Server.
        await Get(TopMarker + "<p>1</p>");
        await Get(TopMarker + RailMarker + "<p>1</p>");

        _ads.Queries.Select(q => string.Join(",", q.Placed!)).Distinct().Count().ShouldBe(2);
    }
}
