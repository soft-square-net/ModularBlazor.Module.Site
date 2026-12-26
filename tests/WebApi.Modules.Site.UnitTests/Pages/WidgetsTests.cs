using System.Text.Json;
using soft.square.net.WebApi.Modules.Site.UseCases;
using soft.square.net.WebApi.Modules.Site.UseCases.Caching;
using soft.square.net.WebApi.Modules.Site.UseCases.Pages;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;
using soft.square.net.WebApi.Modules.Site.UseCases.Widgets;

namespace soft.square.net.WebApi.Modules.Site.UnitTests.Pages;

/// <summary>The tenant's widgets on the site's pages: the two columns, the list after a post, designed pages, failing open.</summary>
public sealed class WidgetsTests
{
    private const string Latest = "<section class=\"mud-widget mud-widget-latest\"><h2 class=\"mud-widget-title\">آخر الأخبار</h2><ul><li><a href=\"/ar/news/a\">خبر</a></li></ul></section>";
    private const string Related = "<section class=\"mud-widget mud-widget-related\" data-widget=\"related\"><h2 class=\"mud-widget-title\">اقرأ أيضًا</h2></section>";

    private readonly FakeSource _source = new();
    private readonly FakeWidgets _widgets = new();
    private readonly TestClock _clock = new();
    private readonly WidgetsMemory _memory = new();

    public WidgetsTests()
    {
        _source.Lists[("ar", SiteListKind.All, null)] = Samples.List("ar", 3);
        _source.Lists[("ar", SiteListKind.Term, "politics")] = Samples.List("ar", 2, new SiteSubject("12", "سياسة", "politics"));
    }

    private static WidgetsPage Page(params (string Area, string Html)[] areas) =>
        new(3, areas.ToDictionary(a => a.Area, a => a.Html));

    private Task<SiteResponse> Get(string path, SiteOptions? options = null) =>
        Samples.Pages(_source, widgets: _widgets, widgetsMemory: _memory, clock: _clock, options: options)
            .GetAsync(new SiteRequest(path, BaseUrl: "https://news.example") { Host = "news.example", SiteName = "Acme News" },
                TestContext.Current.CancellationToken);

    private SitePost Publish(string? category = null) =>
        _source.Publish(Samples.Post(document: new
        {
            schemaId = "post.news", content = new { headline = "عنوان", description = "ملخص", body = "<p>نص</p>" }, children = Array.Empty<object>()
        }) with { CategoryId = category });

    [Fact]
    public async Task ANewStampShowsChangedWidgetsAtOnceInsteadOfWhenTheCachedAnswerExpires()
    {
        var options = new SiteOptions { CacheSeconds = 60, StampCheckSeconds = 0 };
        var state = new FakeState();
        var monitor = new Monitor<SiteOptions>(options);
        var cache = new SiteCache(monitor, _clock, Microsoft.Extensions.Logging.Abstractions.NullLogger<SiteCache>.Instance);
        async Task<string> Home() => (await Samples.Pages(_source, state: state, widgets: _widgets, widgetsMemory: _memory, clock: _clock, options: options, cache: cache)
            .GetAsync(new SiteRequest("ar/", BaseUrl: "https://news.example") { Host = "news.example", SiteName = "Acme News" },
                TestContext.Current.CancellationToken)).Body;

        _widgets.Page = Page((WidgetAreas.HomeSidebar, "<p>first</p>"));
        (await Home()).ShouldContain("first");

        _widgets.Page = Page((WidgetAreas.HomeSidebar, "<p>second</p>"));
        (await Home()).ShouldContain("first");     // still the cached answer: nothing was heard
        await state.RenewStampAsync(TestContext.Current.CancellationToken);   // widgets.changed.v1
        (await Home()).ShouldContain("second");
    }

    // ---- the answer ---------------------------------------------------------------------------------------------------

    [Fact]
    public void TheAnswerKeepsKnownAreasInOrderAndDropsFragmentsThatCouldRunScript()
    {
        var page = WidgetsPage.Parse("""
            { "version": 4, "areas": {
              "home.sidebar": [ { "id": "a", "type": "latest", "html": "<p>one</p>" }, { "id": "b", "type": "text", "html": "<p>two</p>" } ],
              "post.sidebar": [ { "id": "c", "type": "text", "html": "<script>alert(1)</script>" },
                                { "id": "d", "type": "text", "html": "<a href=\"javascript:x\">x</a>" },
                                { "id": "e", "type": "text", "html": "<p onclick=\"x()\">x</p>" },
                                { "id": "f", "type": "text", "html": "<!-- c --><p>x</p>" } ],
              "elsewhere": [ { "id": "g", "type": "text", "html": "<p>x</p>" } ],
              "post.after-body": [ { "id": "h", "type": "related", "html": "" } ] } }
            """);

        page.Version.ShouldBe(4);
        page.Html(WidgetAreas.HomeSidebar).ShouldBe("<p>one</p><p>two</p>");
        page.Html(WidgetAreas.PostSidebar).ShouldBeNull();
        page.Html(WidgetAreas.PostAfterBody).ShouldBeNull();
        page.Areas.Keys.ShouldBe([WidgetAreas.HomeSidebar]);
    }

    [Fact]
    public void ALongFragmentAndANonObjectAnswerAreRefused()
    {
        WidgetsPage.IsSafe(new string('x', WidgetsPage.MaxFragment + 1)).ShouldBeFalse();
        Should.Throw<JsonException>(() => WidgetsPage.Parse("[]"));
        WidgetsPage.Parse("{}").IsEmpty.ShouldBeTrue();
    }

    // ---- list pages ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task TheHomePageHasASidebarAndAListAfterItsPostsInTwoColumns()
    {
        _widgets.Page = Page((WidgetAreas.HomeSidebar, Latest), (WidgetAreas.HomeAfterList, "<p>after</p>"));

        var page = await Get("ar/");

        page.Status.ShouldBe(200);
        page.Body.ShouldContain("<div class=\"site-layout\"><main class=\"site-listing\">");
        page.Body.ShouldContain("<p>after</p></main><aside class=\"site-sidebar\" aria-label=\"الشريط الجانبي\">" + Latest + "</aside></div><footer class=\"site-foot\">");
        page.Body.ShouldContain(".site-layout{display:grid");
        _widgets.Queries.ShouldBe([new WidgetsQuery(WidgetsQuery.Home, "ar")]);
    }

    [Fact]
    public async Task ASectionPageAsksForItsTermAndTakesTheSectionSidebar()
    {
        _widgets.Page = Page((WidgetAreas.SectionSidebar, Latest));

        var page = await Get("ar/politics");

        page.Body.ShouldContain("<aside class=\"site-sidebar\"");
        _widgets.Queries.ShouldBe([new WidgetsQuery(WidgetsQuery.SectionKind, "ar", Section: "12")]);
    }

    [Fact]
    public async Task APageWithoutWidgetsIsExactlyThePageWithoutTheModule()
    {
        var without = await Samples.Pages(_source)
            .GetAsync(new SiteRequest("ar/", BaseUrl: "https://news.example") { Host = "news.example", SiteName = "Acme News" },
                TestContext.Current.CancellationToken);

        foreach (var answer in new WidgetsPage?[] { null, WidgetsPage.None })
        {
            _widgets.Page = answer;
            (await Get("ar/")).Body.ShouldBe(without.Body);
        }
        // Widgets of another kind of page change nothing either.
        _widgets.Page = Page((WidgetAreas.PostSidebar, Latest));
        (await Get("ar/")).Body.ShouldBe(without.Body);
    }

    // ---- posts --------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task ThePostsOwnPageHasASidebarAndTheListAfterItsBody()
    {
        Publish(category: "12-34");
        _widgets.Page = Page((WidgetAreas.PostSidebar, Latest), (WidgetAreas.PostAfterBody, Related));

        var page = await Get("news/a-headline");

        page.Body.ShouldContain("</nav><div class=\"site-layout\"><main>");
        page.Body.ShouldContain("</article>" + Related + "</main><aside class=\"site-sidebar\" aria-label=\"Sidebar\">" + Latest + "</aside></div><footer class=\"site-foot\">");
        _widgets.Queries.Single().Kind.ShouldBe(WidgetsQuery.Post);
        _widgets.Queries.Single().PublicId.ShouldBe("p1");
    }

    [Fact]
    public void TheAmpPageKeepsOneColumnAndTheListAfterItsBody()
    {
        var template = new DefaultTemplate(new RichTextSanitizer());
        var post = Samples.Post(language: "ar");
        var widgets = Page((WidgetAreas.PostSidebar, Latest), (WidgetAreas.PostAfterBody, Related));

        var amp = template.Post(post, "ar", amp: true, "https://news.example/ar/news/a", null, null, widgets);
        var web = template.Post(post, "ar", amp: false, "https://news.example/ar/news/a", null, null, widgets);

        amp.ShouldNotContain("<aside");
        amp.ShouldNotContain("<div class=\"site-layout\">");
        amp.ShouldContain("</article>" + Related + "</main></body></html>");
        web.ShouldContain("<aside class=\"site-sidebar\"");
    }

    [Fact]
    public async Task ADesignedPageGetsTheListBeforeItsEndAndNoSidebar()
    {
        var post = Publish();
        _source.Views[(post.PublicId, SiteView.Page)] = "<!doctype html><html><head><title>t</title></head><body><article><h1>T</h1><p>1</p></article></body></html>";
        _widgets.Page = Page((WidgetAreas.PostSidebar, Latest), (WidgetAreas.PostAfterBody, Related));

        var page = await Get("news/a-headline");

        page.Body.ShouldContain("</article>" + Related + "<footer class=\"site-foot\">");
        page.Body.ShouldNotContain("site-sidebar");
    }

    [Theory]
    [InlineData("<div class=\"seo-related\" data-keyword-links=\"off\"></div>")]
    [InlineData("<ul data-cd-related=\"\"></ul>")]
    [InlineData("<section data-widget=\"related\"></section>")]
    public async Task ADesignedPageThatListsRelatedPostsItselfGetsNoSecondList(string own)
    {
        var post = Publish();
        _source.Views[(post.PublicId, SiteView.Page)] = $"<!doctype html><html><head><title>t</title></head><body><article><h1>T</h1></article>{own}</body></html>";
        _widgets.Page = Page((WidgetAreas.PostAfterBody, Related));

        var page = await Get("news/a-headline");

        page.Body.ShouldNotContain("mud-widget-related");
    }

    // ---- widget-area markers of designed posts ------------------------------------------------------------------------

    private const string Side = "<div class=\"mud-widget-area\" data-widget-area=\"post.sidebar\"></div>";
    private const string After = "<div class=\"mud-widget-area\" data-widget-area=\"post.after-body\"></div>";

    private SitePost PublishDesigned(string body, SiteView view = SiteView.Page)
    {
        var post = Publish();
        _source.Views[(post.PublicId, view)] = $"<!doctype html><html><head><title>t</title></head><body><article><h1>T</h1>{body}</article></body></html>";
        return post;
    }

    [Fact]
    public async Task BothMarkersAreFilledFromTheOneWidgetsCallAndTheDefaultListIsNotAddedAsWell()
    {
        PublishDesigned(Side + "<p>x</p>" + After);
        _widgets.Page = Page((WidgetAreas.PostSidebar, Latest), (WidgetAreas.PostAfterBody, Related));

        var page = await Get("news/a-headline");

        page.Body.ShouldContain("<aside class=\"mud-widget-area\" data-widget-area=\"post.sidebar\">" + Latest + "</aside>");
        page.Body.ShouldContain("<section class=\"mud-widget-area\" data-widget-area=\"post.after-body\">" + Related + "</section>");
        page.Body.ShouldNotContain("<div class=\"mud-widget-area\"");
        page.Body.Split("mud-widget-related").Length.ShouldBe(2); // once, not also before </body>
        _widgets.Queries.Count.ShouldBe(1);
    }

    [Fact]
    public async Task AnAreaHiddenByAnOverrideLeavesNoMarkerBehind()
    {
        PublishDesigned(Side + "<p>x</p>" + After);
        _widgets.Page = Page((WidgetAreas.PostAfterBody, Related)); // the module left post.sidebar out

        var page = await Get("news/a-headline");

        page.Body.ShouldNotContain("post.sidebar");
        page.Body.ShouldContain("data-widget-area=\"post.after-body\">" + Related);
        page.Body.ShouldContain("<p>x</p><section class=\"mud-widget-area\"");
    }

    [Fact]
    public async Task WithWidgetsDownTheMarkersGoAndThePageIsServed()
    {
        PublishDesigned(Side + "<p>x</p>" + After);
        _widgets.Failure = new SiteSourceException("down");

        var page = await Get("news/a-headline");

        page.Status.ShouldBe(200);
        page.Body.ShouldNotContain("mud-widget-area");
        page.Body.ShouldContain("<h1>T</h1><p>x</p></article>");
    }

    [Fact]
    public async Task ASecondMarkerForTheSameAreaIsIgnored()
    {
        PublishDesigned(Side + "<p>x</p>" + Side);
        _widgets.Page = Page((WidgetAreas.PostSidebar, Latest));

        var page = await Get("news/a-headline");

        page.Body.Split("data-widget-area=\"post.sidebar\"").Length.ShouldBe(2);
        page.Body.ShouldContain("</aside><p>x</p></article>");
    }

    [Fact]
    public async Task OnAmpOnlyTheAfterBodyMarkerIsFilledAndTheSidebarNeverShows()
    {
        var post = _source.Publish(Samples.Post(path: "/en/news/a-headline", language: "en"));
        _source.Views[(post.PublicId, SiteView.Amp)] = $"<!doctype html><html><head><title>t</title></head><body><article><h1>T</h1>{Side}{After}</article></body></html>";
        _widgets.Page = Page((WidgetAreas.PostSidebar, Latest), (WidgetAreas.PostAfterBody, Related));

        var seo = new FakeSeo { Settings = Samples.SeoSettings(amp: true) };

        var page = await Samples.Pages(_source, seo: seo, widgets: _widgets, widgetsMemory: _memory, clock: _clock)
            .GetAsync(new SiteRequest("amp/en/news/a-headline", BaseUrl: "https://news.example") { Host = "news.example", SiteName = "Acme News" },
                TestContext.Current.CancellationToken);

        page.Status.ShouldBe(200);

        page.Body.ShouldContain("<section class=\"mud-widget-area\" data-widget-area=\"post.after-body\">" + Related + "</section>");
        page.Body.ShouldNotContain("post.sidebar");
        page.Body.ShouldNotContain(Latest);
        post.PublicId.ShouldNotBeNull();
    }

    [Fact]
    public async Task ADesignWithoutMarkersIsUnchangedAndStillGetsTheDefaultList()
    {
        PublishDesigned("<p>x</p>");
        _widgets.Page = Page((WidgetAreas.PostSidebar, Latest), (WidgetAreas.PostAfterBody, Related));

        var page = await Get("news/a-headline");

        page.Body.ShouldContain("</article>" + Related + "<footer class=\"site-foot\">");
        page.Body.ShouldNotContain("mud-widget-area");
        page.Body.ShouldNotContain(Latest);
    }

    [Fact]
    public async Task ADesignHoldingARelatedListKeepsTheSkipRuleButItsSidebarMarkerIsStillFilled()
    {
        PublishDesigned(Side + "<ul data-cd-related=\"\"></ul>");
        _widgets.Page = Page((WidgetAreas.PostSidebar, Latest), (WidgetAreas.PostAfterBody, Related));

        var page = await Get("news/a-headline");

        page.Body.ShouldContain(Latest);
        page.Body.ShouldNotContain("mud-widget-related");
    }

    // ---- failing open -------------------------------------------------------------------------------------------------

    [Fact]
    public async Task AFailingModuleNeverFailsAPageAndIsNotAskedAgainForTenSeconds()
    {
        _widgets.Failure = new SiteSourceException("down");

        var first = await Get("ar/");
        var second = await Get("ar/");

        first.Status.ShouldBe(200);
        first.Body.ShouldNotContain("site-sidebar");
        second.Status.ShouldBe(200);
        _widgets.Queries.Count.ShouldBe(1);

        _clock.Advance(WidgetsMemory.RetryAfter + TimeSpan.FromSeconds(1));
        await Get("ar/");
        _widgets.Queries.Count.ShouldBe(2);
    }

    [Fact]
    public async Task AFailureUsesTheLastAnswerOfThatPage()
    {
        _widgets.Page = Page((WidgetAreas.HomeSidebar, Latest));
        await Get("ar/");
        _widgets.Failure = new SiteSourceException("down");

        var page = await Get("ar/");

        page.Body.ShouldContain(Latest);
    }

    [Fact]
    public async Task TurnedOffTheModuleIsNeverAsked()
    {
        _widgets.Page = Page((WidgetAreas.HomeSidebar, Latest));

        var page = await Get("ar/", new SiteOptions { CacheSeconds = 0, Widgets = new WidgetsOptions { Enabled = false } });

        page.Body.ShouldNotContain("site-sidebar");
        _widgets.Queries.ShouldBeEmpty();
    }
}
