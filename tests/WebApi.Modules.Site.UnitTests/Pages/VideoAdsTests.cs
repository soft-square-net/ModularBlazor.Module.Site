using System.Net;
using System.Text.RegularExpressions;
using Jint;
using soft.square.net.WebApi.Modules.Site.UseCases.Ads;
using soft.square.net.WebApi.Modules.Site.UseCases.Pages;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;

namespace soft.square.net.WebApi.Modules.Site.UnitTests.Pages;

/// <summary>Ads in the videos of a post's page: the players' plan and report addresses, and the consent script.</summary>
public sealed class VideoAdsTests
{
    private const string Player = "<div data-mud=\"video\" data-src=\"/v.mp4\" data-title=\"5 &gt; 4 > 3\"><video src=\"/v.mp4\" data-mud-fallback></video></div>";

    private static string Page(string body, string head = "") => "<html><head>" + head + "</head><body>" + body + "</body></html>";

    private static string Apply(string html, string? section = "34", string? page = "https://news.example/en/news/a") =>
        VideoAds.Apply(html, section, "en", "p1", page);

    /// <summary>The plan addresses of the page's players, decoded.</summary>
    private static List<string> Plans(string html) =>
        [.. Regex.Matches(html, "data-ad-plan-src=\"([^\"]*)\"").Select(m => WebUtility.HtmlDecode(m.Groups[1].Value))];

    [Fact]
    public void A_player_gets_its_plan_and_report_addresses()
    {
        var html = Apply(Page(Player));

        Plans(html).ShouldBe(["/_ads/plan?section=34&lang=en&post=p1&page=https%3A%2F%2Fnews.example%2Fen%2Fnews%2Fa"]);
        html.ShouldContain("data-title=\"5 &gt; 4 > 3\" data-ad-plan-src=\"/_ads/plan?section=34&amp;lang=en");
        html.ShouldContain(" data-report-url=\"/_ads/video-events\"><video src=\"/v.mp4\" data-mud-fallback>");
        html.ShouldNotContain("data-consent-ads=\""); // the viewer's answer is never in the page itself
    }

    [Fact]
    public void Every_player_gets_them_and_one_script_serves_the_page()
    {
        var html = Apply(Page(Player + "<p>x</p>" + Player));

        Plans(html).Count.ShouldBe(2);
        Regex.Matches(html, "<script").Count.ShouldBe(1);
        html.ShouldContain("<script type=\"module\">" + VideoAds.ConsentScript + "</script></head>");
    }

    [Fact]
    public void What_is_unknown_is_left_out_and_only_an_https_page_is_named()
    {
        Plans(Apply(Page(Player), section: null, page: "http://localhost/en/a")).ShouldBe(["/_ads/plan?lang=en&post=p1"]);
        Plans(Apply(Page(Player), section: null, page: null)).ShouldBe(["/_ads/plan?lang=en&post=p1"]);
    }

    [Theory]
    [InlineData("""{"adPlan":{"type":"mudtail-ad-plan","version":1,"breaks":[]}}""", true)]
    [InlineData("""{"adPlanSrc":"/mine.json"}""", true)]
    [InlineData("""{"adPlan":null}""", false)]
    [InlineData("""{"title":"adPlan"}""", false)]
    [InlineData("not json", false)]
    public void A_video_with_its_own_plan_keeps_it(string options, bool own)
    {
        var video = "<div data-mud=\"video\" data-src=\"/v.mp4\"><script type=\"application/json\">" + options + "</script></div>";

        var html = Apply(Page(video + Player));

        Plans(html).Count.ShouldBe(own ? 1 : 2);
        html.ShouldContain("<script type=\"application/json\">" + options + "</script></div>");
        Regex.Matches(html, "data-report-url").Count.ShouldBe(2); // it may hold Google's ads: it reports and hears the consent too
    }

    [Fact]
    public void Addresses_the_page_already_names_are_kept()
    {
        var html = Apply(Page("<div data-mud=\"video\" data-src=\"/v.mp4\" data-ad-plan-src=\"/mine\" data-report-url=\"/report\"></div>"));

        html.ShouldContain("data-ad-plan-src=\"/mine\" data-report-url=\"/report\"></div>");
        html.ShouldNotContain("/_ads/");
    }

    [Theory]
    [InlineData("PT1M30.5S", "90.5")]
    [InlineData("PT2H", "7200")]
    [InlineData("1:30", null)]
    [InlineData("PT0S", null)]
    public void The_length_is_the_one_the_pages_JSON_LD_gives_the_same_file(string duration, string? seconds)
    {
        var ld = "<script type=\"application/ld+json\">{\"@graph\":[{\"@type\":\"VideoObject\",\"contentUrl\":\"https://x.example/other.mp4\",\"duration\":\"PT9S\"},"
                 + "{\"@type\":\"Article\",\"video\":{\"@type\":\"VideoObject\",\"contentUrl\":\"https://news.example/v.mp4\",\"duration\":\"" + duration + "\"}}]}</script>";

        var plan = Plans(Apply(Page(Player, ld), page: null)).ShouldHaveSingleItem();

        plan.ShouldBe("/_ads/plan?section=34&lang=en&post=p1" + (seconds is null ? "" : "&duration=" + seconds));
    }

    [Fact]
    public void A_page_without_a_player_is_unchanged()
    {
        var html = Page("<video src=\"/v.mp4\" controls></video><p title='data-mud=\"video\"'>data-mud=\"video\"</p>");

        Apply(html).ShouldBe(html);
    }

    // ----- the page as served -----

    private readonly FakeSource _source = new();
    private readonly FakeAds _ads = new()
    {
        Page = AdsPage.Parse("""{"enabled":true,"cmp":{"kind":"google","publisherId":"ca-pub-1234567890123456"},"slots":[{"id":"top","type":"top-banner"}]}""")
    };

    private Task<SiteResponse> Get() =>
        Samples.Pages(_source, ads: _ads)
            .GetAsync(new SiteRequest("news/a-headline", BaseUrl: "https://news.example") { Host = "news.example" }, TestContext.Current.CancellationToken);

    private void Publish(bool designed)
    {
        var post = _source.Publish(Samples.Post(document: new
        {
            schemaId = "post.news",
            content = new { headline = "A headline", description = "In short.", body = "<p>One</p><p>Two</p>" },
            children = Array.Empty<object>()
        }) with { CategoryId = "12-34" });
        if (designed) _source.Views[(post.PublicId, SiteView.Page)] = Page("<article><h1>T</h1>" + Player + "</article>");
    }

    [Fact]
    public async Task A_published_page_with_ads_connects_its_players_after_the_player_script()
    {
        Publish(designed: true);

        var page = await Get();

        Plans(page.Body).ShouldHaveSingleItem().ShouldStartWith("/_ads/plan?section=34&lang=en&post=");
        page.Body.ShouldContain("data-report-url=\"/_ads/video-events\"");
        page.Body.IndexOf(VideoAds.ConsentScript, StringComparison.Ordinal)
            .ShouldBeGreaterThan(page.Body.IndexOf(VideoScript.Url, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Without_ads_and_on_the_AMP_page_the_players_stay_as_they_are()
    {
        var post = _source.Publish(Samples.Post(title: "Hello", path: "/en/news/hello", language: "en"));
        _source.Views[(post.PublicId, SiteView.Page)] = _source.Views[(post.PublicId, SiteView.Amp)] = Page(Player);
        var seo = new FakeSeo { Settings = Samples.SeoSettings(amp: true) };

        foreach (var (path, ads) in new[] { ("en/news/hello", null), ("amp/en/news/hello", _ads) })
        {
            var page = await Samples.Pages(_source, seo: seo, ads: ads)
                .GetAsync(new SiteRequest(path, BaseUrl: "https://news.example"), TestContext.Current.CancellationToken);

            page.Status.ShouldBe(200);
            page.Body.ShouldContain(Player);
            page.Body.ShouldNotContain("__tcfapi");
        }
    }

    [Fact]
    public async Task A_page_with_ads_and_no_video_gets_no_consent_script()
    {
        Publish(designed: false);

        (await Get()).Body.ShouldNotContain("data-consent-ads");
    }

    [Fact]
    public void The_sites_own_page_runs_the_script_by_its_nonce()
    {
        var html = AdsInjection.Apply(Apply(Page(Player)), _ads.Page!, designed: false, null, "abc");

        html.ShouldContain("<script nonce=\"abc\" type=\"module\">" + VideoAds.ConsentScript);
    }

    // ----- the consent script, run in Jint against a fake page -----

    private const string FakePage =
        """
        var said = [], timers = [], listener = null, window = globalThis;
        var el = { attrs: {}, setAttribute(n, v) { this.attrs[n] = v; }, mudVideo: { setConsent(c) { said.push(c.ads); } } };
        var late = { attrs: {}, setAttribute(n, v) { this.attrs[n] = v; } };
        var document = { querySelectorAll() { return [el, late]; } };
        var setInterval = f => timers.push(f), clearInterval = id => { timers[id - 1] = null; };
        var tick = () => timers.forEach(f => f && f());
        var cmp = () => { window.__tcfapi = (command, version, cb) => { listener = cb; }; };
        var yes = (more) => Object.assign({ gdprApplies: true, eventStatus: 'tcloaded',
            purpose: { consents: { 1: true, 2: true, 7: true }, legitimateInterests: { 9: true, 10: true } }, vendor: { consents: { 755: true } } }, more);
        """;

    private static Engine Script(bool cmpFirst = true)
    {
        var engine = new Engine();
        engine.Execute(FakePage);
        if (cmpFirst) engine.Execute("cmp()");
        engine.Execute(VideoAds.ConsentScript);
        return engine;
    }

    private static string Said(Engine engine) => engine.Evaluate("said.join(' ')").AsString();

    [Theory]
    [InlineData("yes()", "true")]
    [InlineData("{ gdprApplies: false }", "true")]
    [InlineData("yes({ eventStatus: 'useractioncomplete' })", "true")]
    [InlineData("yes({ eventStatus: 'cmpuishown' })", "")] // no answer yet
    [InlineData("yes({ purpose: { consents: { 2: true, 7: true, 9: true, 10: true } } })", "false")] // no storage
    [InlineData("yes({ purpose: { consents: { 1: true, 2: true } } })", "false")]
    [InlineData("yes({ vendor: { consents: { 1: true } } })", "false")] // not Google
    [InlineData("{ gdprApplies: true, eventStatus: 'tcloaded' }", "false")]
    public void The_players_hear_the_viewers_answer(string answer, string said)
    {
        var engine = Script();

        engine.Execute($"listener({answer}, true)");

        Said(engine).ShouldBe(said);
        engine.Evaluate("late.attrs['data-consent-ads'] || ''").AsString().ShouldBe(said); // a player not made yet reads it
    }

    [Fact]
    public void A_changed_answer_reaches_the_players_too()
    {
        var engine = Script();

        engine.Execute("listener(yes(), true); listener(yes({ eventStatus: 'cmpuishown' }), true)");
        engine.Execute("listener({ gdprApplies: true, eventStatus: 'useractioncomplete' }, true); listener(yes(), true)");

        Said(engine).ShouldBe("true false true");
    }

    [Fact]
    public void A_late_consent_tool_is_waited_for_and_without_one_nothing_is_said()
    {
        var engine = Script(cmpFirst: false);
        engine.Execute("tick(); tick()");
        Said(engine).ShouldBeEmpty();

        engine.Execute("cmp(); tick(); listener(yes(), true); tick()");
        Said(engine).ShouldBe("true");
        engine.Evaluate("timers.every(t => t === null)").AsBoolean().ShouldBeTrue();
    }

    [Fact]
    public void A_failing_consent_tool_is_no_consent()
    {
        var engine = Script(cmpFirst: false);
        engine.Execute("window.__tcfapi = () => { throw new Error('broken'); }; tick()");
        Said(engine).ShouldBeEmpty();

        engine = Script();
        engine.Execute("listener(null, false)");
        Said(engine).ShouldBeEmpty();
    }
}
