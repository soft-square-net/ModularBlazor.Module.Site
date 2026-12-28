using soft.square.net.WebApi.Modules.Site.UseCases;
using soft.square.net.WebApi.Modules.Site.UseCases.Pages;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;
using soft.square.net.WebApi.Modules.Site.UseCases.Templates;
using soft.square.net.WebApi.Modules.Site.UseCases.Widgets;

namespace soft.square.net.WebApi.Modules.Site.UnitTests.Pages;

public class TemplateTests
{
    private readonly FakeSource _source = new();
    private readonly FakeTemplates _templates = new();
    private readonly FakeWidgets _widgets = new();
    private readonly TemplatesMemory _memory = new();
    private readonly TestClock _clock = new();

    public TemplateTests()
    {
        foreach (var language in new[] { "ar", "en" })
        {
            _source.Lists[(language, SiteListKind.All, null)] = Samples.List(language, 6);
            _source.Lists[(language, SiteListKind.Term, "sport")] = Samples.List(language, 2, new SiteSubject("9", "Sport", "sport"));
        }
        _widgets.Page = new WidgetsPage(1, new Dictionary<string, string>
        {
            [WidgetAreas.HomeSidebar] = "<div class=\"mud-widget\">side</div>",
            [WidgetAreas.HomeAfterList] = "<div class=\"mud-widget\">after</div>"
        });
    }

    private static LayoutRegion Main(int width = 12, int? limit = null) => new(RegionTypes.Main, width, Limit: limit);

    private static LayoutRegion Latest(int limit, string? title = null) =>
        new(RegionTypes.Posts, 12, Limit: limit, Source: "latest", Title: title);

    private static LayoutRegion Side(int width = 4) => new(RegionTypes.Widgets, width, Area: WidgetAreas.HomeSidebar);

    private static PageLayout Layout(params LayoutRegion[][] rows) => new(rows);

    private Task<SiteResponse> Get(string path, string? page = null, ISiteTemplatesSource? templates = null) =>
        Samples.Pages(_source, widgets: _widgets, clock: _clock, templates: templates ?? _templates, templatesMemory: _memory)
            .GetAsync(new SiteRequest(path, BaseUrl: "https://news.example") { Host = "news.example", SiteName = "Acme News", Page = page },
                TestContext.Current.CancellationToken);

    private Task<SiteResponse> Plain(string path) =>
        Samples.Pages(_source, widgets: _widgets, clock: _clock)
            .GetAsync(new SiteRequest(path, BaseUrl: "https://news.example") { Host = "news.example", SiteName = "Acme News" },
                TestContext.Current.CancellationToken);

    private static int Count(string text, string part) => text.Split(part).Length - 1;

    [Theory]
    [InlineData("ar/")]
    [InlineData("en/")]
    [InlineData("en/sport")]
    public async Task WithoutATemplateOrWhenItFailsThePageIsTheBuiltInOne(string path)
    {
        var built = (await Plain(path)).Body;

        (await Get(path)).Body.ShouldBe(built);
        _templates.Failure = new SiteSourceException("down");
        (await Get(path)).Body.ShouldBe(built);
    }

    [Theory]
    [InlineData("ar")]
    [InlineData("en")]
    public async Task ATemplateLaysTheHomePageOutInRows(string language)
    {
        _templates.Pages["home"] = Layout(
            [Latest(2, "Top")],
            [Main(8), Side()],
            [new(RegionTypes.Text, 6, Title: "About", Text: "Who <we> are"), new(RegionTypes.Widgets, 6, Area: WidgetAreas.HomeAfterList)]);

        var page = await Get(language + "/");

        page.Status.ShouldBe(200);
        Golden.Match("home-template." + language, page.Body);
    }

    [Fact]
    public async Task ASectionsOwnTemplateReplacesTheDefaultOnItsPageOnly()
    {
        _source.Lists[("en", SiteListKind.Term, "culture")] = Samples.List("en", 2, new SiteSubject("4", "Culture", "culture"));
        var own = Layout([new(RegionTypes.Text, 12, Text: "Match day")], [Main(limit: 1)]);
        _templates.Pages["section"] = Layout([new(RegionTypes.Text, 12, Text: "Every section")], [Main()]) with
        {
            Sections = new Dictionary<string, PageLayout> { ["sport"] = own }
        };

        var sport = (await Get("en/sport")).Body;
        sport.ShouldContain("Match day");
        sport.ShouldNotContain("Every section");
        sport.ShouldContain("?page=2"); // its own number of posts per page
        (await Get("en/culture")).Body.ShouldContain("Every section");
        // The module fails: its last answer still tells the sections apart.
        _templates.Failure = new SiteSourceException("down");
        (await Get("en/sport")).Body.ShouldContain("Match day");
        _templates.Queries.Distinct().ShouldBe(["section en", "home en"], ignoreOrder: true);
    }

    [Fact]
    public async Task WithoutADefaultOnlyTheSectionWithATemplateHasOne()
    {
        _source.Lists[("en", SiteListKind.Term, "culture")] = Samples.List("en", 2, new SiteSubject("4", "Culture", "culture"));
        var built = (await Plain("en/culture")).Body;
        _templates.Pages["section"] = new PageLayout([], new Dictionary<string, PageLayout> { ["sport"] = Layout([new(RegionTypes.Text, 12, Text: "Match day")], [Main()]) });

        (await Get("en/sport")).Body.ShouldContain("Match day");
        (await Get("en/culture")).Body.ShouldBe(built);
    }

    [Fact]
    public void TheSectionsTemplatesAreReadAndABrokenOneIsNone()
    {
        const string main = """[{"regions":[{"type":"main","width":12}]}]""";
        var layout = PageLayout.Parse($$$"""{"rows":{{{main}}},"sections":{"sport":[{"regions":[{"type":"main","width":6,"block":"cards"}]}],"culture":[{"regions":[]}],"local":5}}""");

        layout.Sections!.Keys.ShouldBe(["sport"]);
        layout.For("sport").Main!.Width.ShouldBe(6);
        layout.For("culture").ShouldBeSameAs(layout);
        layout.For(null).ShouldBeSameAs(layout);
        PageLayout.Parse($$$"""{"rows":[],"sections":{"sport":{{{main}}}}}""").For("local").IsEmpty.ShouldBeTrue();
        PageLayout.Parse($$$"""{"rows":{{{main}}},"sections":null}""").Sections.ShouldBeNull();
    }

    [Fact]
    public async Task AnAuthorPageKeepsWhoTheyAreAboveTheRows()
    {
        var mona = new SiteSubject("7", "Mona Ali", "mona-ali", "Reports on sport.", Image: "https://img.example/mona.jpg",
            Links: [new SiteProfileLink("Blog", "https://mona.example")]);
        _source.Lists[("en", SiteListKind.Author, "mona-ali")] = Samples.List("en", 2, mona);
        var built = (await Get("en/authors/mona-ali")).Body;

        _templates.Pages["author"] = Layout([new(RegionTypes.Text, 12, Text: "Our writers")], [Main(limit: 2)]);
        var body = (await Get("en/authors/mona-ali")).Body;

        built.ShouldNotContain("site-template");
        body.ShouldContain("class=\"site-photo\"");
        body.ShouldContain("Reports on sport.");
        body.ShouldContain("https://mona.example");
        body.ShouldContain(".site-photo{");
        body.IndexOf("Mona Ali</h1>", StringComparison.Ordinal).ShouldBeLessThan(body.IndexOf("Our writers", StringComparison.Ordinal));
        body.ShouldContain("story-1");
    }

    [Fact]
    public async Task APostTypePageHasItsOwnTemplate()
    {
        _source.Kinds.Add(new SitePostKind("post.recipe", "recipes", new Dictionary<string, string> { ["en"] = "Recipes" }));
        _source.Lists[("en", SiteListKind.PostKind, "post.recipe")] = Samples.List("en", 2);
        _templates.Pages["kind"] = Layout([Main(8), new(RegionTypes.Text, 4, Text: "Cook at home")]);

        var body = (await Get("en/recipes")).Body;

        body.ShouldContain("Cook at home");
        body.ShouldContain("site-w8");
        _templates.Queries.ShouldContain("kind en");
    }

    [Fact]
    public async Task APostWithoutADesignIsLaidOutAroundItsArticle()
    {
        var post = Samples.Post();
        _source.Publish(post);
        _source.Lists[(post.Language!, SiteListKind.All, null)] = Samples.List(post.Language!, 4);
        _widgets.Page = new WidgetsPage(1, new Dictionary<string, string>
        {
            [WidgetAreas.PostSidebar] = "<div class=\"mud-widget\">side</div>",
            [WidgetAreas.PostAfterBody] = "<div class=\"mud-widget\">after</div>"
        });
        var path = post.CanonicalPath!.TrimStart('/');
        var built = (await Get(path)).Body;
        (await Plain(path)).Body.ShouldBe(built);
        built.ShouldNotContain("rel=\"stylesheet\""); // no lists, so nothing to draw

        _templates.Pages["post"] = Layout([new(RegionTypes.Main, 8), new(RegionTypes.Widgets, 4, Area: WidgetAreas.PostSidebar)],
            [Latest(2, "More")]);
        var page = await Get(path);

        page.Status.ShouldBe(200);
        Count(page.Body, "<article>").ShouldBe(1);
        Count(page.Body, "<h1>").ShouldBe(1);
        page.Body.ShouldContain("site-region site-w8\"><article>");
        page.Body.ShouldContain("css/packs/editorial.min.css\"><style>");
        page.Body.ShouldContain(">side<");
        page.Body.ShouldNotContain(">after<"); // the template places no widgets under the post
        page.Body.ShouldContain("More</h2>");
        page.Body.ShouldNotContain("story-1\">"); // story 1 is this post: no list repeats it
        page.Body.ShouldContain("story-2");
        page.Body.ShouldContain("story-3");
        page.Body.ShouldNotContain("story-4");
        page.ContentSecurityPolicy.ShouldBe(DefaultTemplate.ListCsp);
        page.Body.ShouldContain("application/ld+json");
    }

    [Fact]
    public async Task APostShowsOncePerPage()
    {
        _templates.Pages["home"] = Layout([Latest(2)], [Main()], [Latest(3)]);

        var body = (await Get("en/")).Body;

        for (var n = 1; n <= 6; n++) Count(body, $"/en/news/story-{n}\">").ShouldBe(1, $"story {n}");
    }

    [Fact]
    public async Task TheMainRegionSetsThePageSizeAndLaterPagesKeepOnlyItAndTheSidebar()
    {
        _templates.Pages["home"] = Layout([Latest(2, "Top")], [Main(8, limit: 4), Side()],
            [new(RegionTypes.Widgets, 12, Area: WidgetAreas.HomeAfterList)]);

        var body = (await Get("en/", page: "2")).Body;

        body.ShouldContain("story-5");
        body.ShouldContain(">side<");
        body.ShouldNotContain(">after<");
        body.ShouldNotContain("Top</h2>");
    }

    [Fact]
    public async Task ARegionWithoutItsSourceIsLeftOutAndTheRowClosesUp()
    {
        _templates.Pages["home"] = Layout([Main(8), new(RegionTypes.Posts, 4, Source: "term", Value: "deleted")]);

        var body = (await Get("en/")).Body;

        body.ShouldContain("site-region site-w12");
        body.ShouldNotContain("site-region site-w8");
    }

    [Fact]
    public async Task AKindWithoutATemplateKeepsItsPage()
    {
        _templates.Pages["home"] = Layout([Main()]);

        (await Get("en/sport")).Body.ShouldBe((await Plain("en/sport")).Body);
    }

    [Fact]
    public void TheModulesAnswerIsBounded()
    {
        var layout = PageLayout.Parse("""
            {"rows":[{"regions":[{"type":"main","width":99,"limit":5000},{"type":"frame"},
            {"type":"posts","width":4,"limit":100,"source":{"kind":"term","value":"sport"}}]}]}
            """);

        layout.Rows.Single().Select(r => (r.Type, r.Width, r.Limit)).ShouldBe([("main", 12, 100), ("posts", 4, 20)]);
        PageLayout.Parse("""{"rows":[{"regions":[{"type":"text","text":"x"}]}]}""").IsEmpty.ShouldBeTrue();
        Should.Throw<System.Text.Json.JsonException>(() => PageLayout.Parse("[]"));
    }
}
