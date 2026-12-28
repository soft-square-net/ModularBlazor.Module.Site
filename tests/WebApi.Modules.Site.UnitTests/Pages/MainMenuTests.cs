using System.Text.Json;
using soft.square.net.WebApi.Modules.Site.UseCases.Pages;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;
using soft.square.net.WebApi.Modules.Site.UseCases.Templates;

namespace soft.square.net.WebApi.Modules.Site.UnitTests.Pages;

/// <summary>The header's menu: the one an editor made, with its dropdowns, or the home page's sections.</summary>
public class MainMenuTests
{
    private readonly FakeSource _source = new();
    private readonly FakeTemplates _templates = new();
    private readonly TemplatesMemory _memory = new();

    public MainMenuTests()
    {
        _source.Lists[("en", SiteListKind.All, null)] = Samples.List("en", 3);
        _source.Lists[("en", SiteListKind.Term, "football")] = Samples.List("en", 2, new SiteSubject("6", "Football", "football"));
        _templates.Pages["home"] = new PageLayout([[new(RegionTypes.Posts, 12, Limit: 2, Source: "term", Value: "local", Title: "Local")], [new(RegionTypes.Main, 12)]]);
    }

    private static SiteMenu Menu() => new(
        [new("sport", "Sport & more", [new("football", "Football", []), new("tennis", "Tennis", [])]), new("culture", "Culture", [])]);

    private async Task<string> Nav(string path = "en/", TimeProvider? clock = null)
    {
        var html = (await Samples.Pages(_source, templates: _templates, templatesMemory: _memory, clock: clock)
            .GetAsync(new SiteRequest(path, BaseUrl: "https://news.example"), TestContext.Current.CancellationToken)).Body;
        var from = html.IndexOf("<nav class=\"site-menu\"", StringComparison.Ordinal);
        return from < 0 ? "" : html[from..html.IndexOf("</nav>", from, StringComparison.Ordinal)];
    }

    [Fact]
    public async Task TheEditorsMenuReplacesTheHomePagesSectionsAndSubSectionsAreADropdown()
    {
        _templates.Menu = Menu();

        var nav = await Nav();

        nav.ShouldContain("<li class=\"site-more\"><a href=\"/en/sport\">Sport &amp; more</a><details name=\"site-menu\">" +
            "<summary aria-label=\"Sub-sections of Sport &amp; more\"></summary></details><ul class=\"site-sub\">" +
            "<li><a href=\"/en/football\">Football</a></li><li><a href=\"/en/tennis\">Tennis</a></li></ul></li>");
        nav.ShouldContain("<li><a href=\"/en/culture\">Culture</a></li>");
        nav.ShouldNotContain("Local");
    }

    [Fact]
    public async Task ASubSectionsPageMarksItselfAndItsSection()
    {
        _templates.Menu = Menu();

        var nav = await Nav("en/football");

        nav.ShouldContain("<a href=\"/en/football\" aria-current=\"page\">");
        nav.ShouldContain("<a href=\"/en/sport\" aria-current=\"true\">");
    }

    [Fact]
    public async Task WithoutAMenuTheHomePagesSectionsAreTheMenuAndAnEmptyMenuHidesIt()
    {
        (await Nav()).ShouldContain("<li><a href=\"/en/local\">Local</a></li>");
        _templates.Menu = new SiteMenu([]);
        (await Nav()).ShouldBeEmpty();
    }

    [Fact]
    public async Task AFailureKeepsTheLastMenuElseTheHomePagesSections()
    {
        _templates.MenuFailure = new SiteSourceException("down");
        (await Nav()).ShouldContain("Local");

        var later = new TestClock();
        later.Advance(TimeSpan.FromMinutes(1));
        _templates.MenuFailure = null;
        _templates.Menu = Menu();
        (await Nav(clock: later)).ShouldContain("Football");
        _templates.MenuFailure = new SiteSourceException("down");
        (await Nav(clock: later)).ShouldContain("Football");
    }

    [Theory]
    [InlineData("en/tennis", "tennis")]
    [InlineData("en/tennis", "7")] // the menu may name a section by its id
    [InlineData("ar/tennis", "tennis")]
    public async Task ASectionInTheMenuWithNoPostsSaysSo(string path, string term)
    {
        _templates.Menu = new SiteMenu([new("sport", "Sport", [new(term, "Tennis", [])])]);
        NoPosts();

        var page = await Get(path);

        page.Status.ShouldBe(200);
        page.NoIndex.ShouldBeTrue();
        page.Body.ShouldContain("<h1>Tennis</h1><p>" + (path.StartsWith("ar") ? "لا توجد مواد في هذا القسم بعد." : "There are no posts in this section yet.") + "</p>");
        page.Body.ShouldNotContain("<ul class=\"site-list\">");
        page.Body.ShouldNotContain("/tennis/feed.xml");
        (await Get(path, "2")).Status.ShouldBe(404);
    }

    [Fact]
    public async Task ASectionWithNoPostsSaysSoInItsTemplateToo()
    {
        _templates.Menu = Menu();
        _templates.Pages["section"] = new PageLayout([[new(RegionTypes.Main, 12)]]);
        NoPosts();

        var page = await Get("en/tennis");

        page.Status.ShouldBe(200);
        page.Body.ShouldContain("There are no posts in this section yet.");
        page.Body.ShouldNotContain("<ul class=\"site-list\">");
    }

    [Fact]
    public async Task ASectionWithNoPostsThatIsNotInTheMenuIsNotFound()
    {
        _templates.Menu = new SiteMenu([new("culture", "Culture", [])]);
        NoPosts();

        (await Get("en/tennis")).Status.ShouldBe(404);
    }

    private void NoPosts()
    {
        foreach (var language in new[] { "en", "ar" })
            _source.Lists[(language, SiteListKind.Term, "tennis")] = Samples.List(language, 0, new SiteSubject("7", "Tennis", "tennis"));
    }

    private Task<SiteResponse> Get(string path, string? page = null) =>
        Samples.Pages(_source, templates: _templates, templatesMemory: _memory)
            .GetAsync(new SiteRequest(path, BaseUrl: "https://news.example") { Page = page }, TestContext.Current.CancellationToken);

    [Fact]
    public void TheAnswerIsReadAsItIsAndBounded()
    {
        var menu = SiteMenu.Parse("""
            {"version":3,"entries":[{"term":"sport","title":"رياضة","entries":[{"term":"football","title":"كرة القدم","entries":[{"term":"x","title":"x"}]},{"term":".."  ,"title":"x"}]},
             {"term":"none"},5,{"term":"culture","title":"ثقافة"}]}
            """);

        menu.Entries.Select(e => e.Term).ShouldBe(["sport", "culture"]);
        menu.Entries[0].Entries.ShouldHaveSingleItem().Entries.ShouldBeEmpty(); // two levels
        SiteMenu.Parse($$"""{"entries":[{{string.Join(',', Enumerable.Range(0, 30).Select(n => $$"""{"term":"t{{n}}","title":"t"}"""))}}]}""").Entries.Count.ShouldBe(SiteMenu.MaxEntries);
        Should.Throw<JsonException>(() => SiteMenu.Parse("[]"));
    }
}
