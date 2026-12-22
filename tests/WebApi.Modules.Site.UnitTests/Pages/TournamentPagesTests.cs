using soft.square.net.WebApi.Modules.Site.UseCases;
using soft.square.net.WebApi.Modules.Site.UseCases.Pages;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;
using soft.square.net.WebApi.Modules.Site.UseCases.Tournaments;

namespace soft.square.net.WebApi.Modules.Site.UnitTests.Pages;

/// <summary>The tournament pages: /{lang}/tournaments, a tournament and a team, in Arabic (right to left) and English.</summary>
public sealed class TournamentPagesTests
{
    private const string Standings = "<section class=\"tournament-standings\"><table class=\"tournament-table\"><tbody><tr data-team=\"7\"><td>1</td><th scope=\"row\"><bdi>الأهلي</bdi></th><td>3</td></tr></tbody></table></section>";
    private const string Teams = "<section class=\"tournament-teams\"><ul><li data-team=\"7\"><bdi>الأهلي</bdi></li></ul></section>";

    private sealed class FakeTournaments : ITournamentsSource
    {
        public bool Failing { get; set; }
        public List<string> Asked { get; } = [];

        public Task<TournamentList?> ListAsync(string language, int page, CancellationToken ct)
        {
            Asked.Add($"list {language} {page}");
            if (Failing) throw new SiteSourceException("The Tournament module answered 500.");
            return Task.FromResult<TournamentList?>(new TournamentList([new TournamentListItem(1, "دوري الصيف", "football", new DateOnly(2027, 1, 1), null, 8)], page, 20, 1));
        }

        public Task<TournamentView?> GetAsync(int id, string language, bool arabicDigits, CancellationToken ct)
        {
            Asked.Add($"get {id} {language} {arabicDigits}");
            return Task.FromResult<TournamentView?>(id == 1
                ? new TournamentView(1, "دوري الصيف", new DateOnly(2027, 1, 1), new DateOnly(2027, 2, 1), new Dictionary<string, string> { ["standings"] = Standings, ["teams"] = Teams }, "football")
                : null);
        }

        public Task<TournamentTeamView?> GetTeamAsync(int id, int teamId, string language, bool arabicDigits, CancellationToken ct) =>
            Task.FromResult<TournamentTeamView?>(id == 1 && teamId == 7 ? new TournamentTeamView(1, 7, "الأهلي", "<section class=\"tournament-team\"><h2><bdi>الأهلي</bdi></h2></section>") : null);
    }

    private readonly FakeSource _source = new();
    private readonly FakeTournaments _tournaments = new();

    private Task<SiteResponse> Get(string path, bool enabled = true, bool digits = false) =>
        Samples.Pages(_source, tournaments: _tournaments, options: new SiteOptions { CacheSeconds = 0, Tournaments = { Enabled = enabled, ArabicDigits = digits } })
            .GetAsync(new SiteRequest(path, BaseUrl: "https://news.example") { Host = "news.example" }, TestContext.Current.CancellationToken);

    [Fact]
    public async Task The_list_page_links_each_tournament_and_is_right_to_left_in_arabic()
    {
        var page = await Get("ar/tournaments");

        page.Status.ShouldBe(200);
        page.Body.ShouldContain("dir=\"rtl\"");
        page.Body.ShouldContain("<a href=\"/ar/tournaments/1\">دوري الصيف</a>");
        page.ContentSecurityPolicy.ShouldBe(TournamentPages.Csp);
        page.Body.ShouldNotContain("<script");
    }

    [Fact]
    public async Task The_english_list_is_left_to_right()
    {
        var page = await Get("en/tournaments");

        page.Body.ShouldContain("dir=\"ltr\"");
        page.Body.ShouldContain("8 teams");
    }

    [Fact]
    public async Task A_tournament_page_holds_the_modules_sections_with_the_team_names_as_links()
    {
        var page = await Get("ar/tournaments/1");

        page.Status.ShouldBe(200);
        page.Body.ShouldContain("tournament-standings");
        page.Body.ShouldContain("<a href=\"/ar/tournaments/1/teams/7\"><bdi>الأهلي</bdi></a>");
        page.Body.IndexOf("<section class=\"tournament-standings", StringComparison.Ordinal).ShouldBeLessThan(page.Body.IndexOf("<section class=\"tournament-teams", StringComparison.Ordinal));
        page.Body.ShouldContain("<link rel=\"canonical\" href=\"/ar/tournaments/1\">");
    }

    [Fact]
    public async Task A_team_page_links_back_to_its_tournament()
    {
        var page = await Get("ar/tournaments/1/teams/7");

        page.Status.ShouldBe(200);
        page.Body.ShouldContain("<a href=\"/ar/tournaments/1\">دوري الصيف</a>");
        page.Body.ShouldContain("tournament-team");
    }

    [Theory]
    [InlineData("ar/tournaments/2")]          // not published or unknown
    [InlineData("ar/tournaments/abc")]
    [InlineData("ar/tournaments/1/teams/99")] // not in the tournament
    [InlineData("ar/tournaments/1/other")]
    [InlineData("ar/tournaments/1/teams")]
    public async Task What_the_module_does_not_have_is_a_404(string path) => (await Get(path)).Status.ShouldBe(404);

    [Fact]
    public async Task Switched_off_the_addresses_are_ordinary_ones()
    {
        (await Get("ar/tournaments", enabled: false)).Status.ShouldBe(404);
        _tournaments.Asked.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_failing_module_is_a_503_never_a_404()
    {
        _tournaments.Failing = true;

        (await Get("ar/tournaments")).Status.ShouldBe(503);
    }

    [Fact]
    public async Task A_trailing_slash_and_capital_letters_go_to_the_plain_address()
    {
        var slash = await Get("ar/tournaments/1/");
        var capital = await Get("AR/tournaments/1");

        slash.Status.ShouldBe(301);
        slash.Location.ShouldBe("/ar/tournaments/1");
        capital.Location.ShouldBe("/ar/tournaments/1");
    }

    [Fact]
    public async Task Arabic_digits_are_asked_only_for_arabic_pages_and_only_when_the_tenant_wants_them()
    {
        await Get("ar/tournaments/1", digits: true);
        await Get("en/tournaments/1", digits: true);
        await Get("ar/tournaments/1", digits: false);

        _tournaments.Asked.ShouldBe(["get 1 ar True", "get 1 en False", "get 1 ar False"]);
    }

    [Fact]
    public void A_module_fragment_with_a_script_is_dropped_by_the_parser()
    {
        var view = TournamentView.Parse("""{"id":1,"name":"x","sections":{"standings":"<table></table>","bracket":"<script>alert(1)</script>","fixtures":"<p onclick=\"x()\">"}}""");

        view.Sections.Keys.ShouldBe(["standings"]);
    }

    private static System.Text.Json.Nodes.JsonArray LdOf(string body)
    {
        const string start = "<script type=\"application/ld+json\">";
        var from = body.IndexOf(start, StringComparison.Ordinal) + start.Length;
        return System.Text.Json.Nodes.JsonNode.Parse(body[from..body.IndexOf("</script>", from, StringComparison.Ordinal)])!.AsArray();
    }

    [Fact]
    public async Task A_tournament_page_describes_itself_as_a_sports_event_with_a_breadcrumb()
    {
        var ld = LdOf((await Get("ar/tournaments/1")).Body);

        ld[0]!["@type"]!.GetValue<string>().ShouldBe("SportsEvent");
        ld[0]!["name"]!.GetValue<string>().ShouldBe("دوري الصيف");
        ld[0]!["sport"]!.GetValue<string>().ShouldBe("Soccer");
        ld[0]!["startDate"]!.GetValue<string>().ShouldBe("2027-01-01");
        ld[0]!["endDate"]!.GetValue<string>().ShouldBe("2027-02-01");
        ld[0]!["inLanguage"]!.GetValue<string>().ShouldBe("ar");
        ld[0]!["url"]!.GetValue<string>().ShouldBe("https://news.example/ar/tournaments/1");
        ld[1]!["@type"]!.GetValue<string>().ShouldBe("BreadcrumbList");
        ld[1]!["itemListElement"]!.AsArray().Select(i => i!["item"]!.GetValue<string>())
            .ShouldBe(["https://news.example/ar/tournaments", "https://news.example/ar/tournaments/1"]);
    }

    [Fact]
    public void A_name_cannot_end_the_json_ld_block()
    {
        var view = new TournamentView(1, "x</script><script>alert(1)</script>", null, null, new Dictionary<string, string>());

        var json = TournamentPages.JsonLd("en", view, "/en/tournaments/1", null);

        json.ShouldNotContain("</script");
        json.ShouldNotContain("<");
        System.Text.Json.Nodes.JsonNode.Parse(json)![0]!["name"]!.GetValue<string>().ShouldBe(view.Name);
        System.Text.Json.Nodes.JsonNode.Parse(json)![0]!["url"]!.GetValue<string>().ShouldBe("/en/tournaments/1"); // no site address: a path
        System.Text.Json.Nodes.JsonNode.Parse(json)![0]!.AsObject().ContainsKey("sport").ShouldBeFalse();
    }
}
