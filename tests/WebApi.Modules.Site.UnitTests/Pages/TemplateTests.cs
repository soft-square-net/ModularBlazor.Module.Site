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
