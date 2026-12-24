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

        public Task<TournamentReportMatch?> GetReportMatchAsync(string reportPublicId, string language, CancellationToken ct)
        {
            Asked.Add($"report {reportPublicId} {language}");
            if (Failing) throw new SiteSourceException("The Tournament module answered 500.");
            return Task.FromResult<TournamentReportMatch?>(reportPublicId == "rep1" ? new TournamentReportMatch(1, "دوري <الصيف>", "الأهلي", "الزمالك", 2, 1) : null);
        }

        public Task<TournamentMatchPage?> GetMatchAsync(int id, int number, string language, bool arabicDigits, CancellationToken ct)
        {
            Asked.Add($"match {id} {number} {language} {arabicDigits}");
            if (Failing) throw new SiteSourceException("The Tournament module answered 500.");
            return Task.FromResult<TournamentMatchPage?>(id == 1 && number == 3
                ? new TournamentMatchPage(1, "دوري الصيف", 3, "الأهلي", "الزمالك", 2, 1, new DateTimeOffset(2027, 3, 5, 18, 30, 0, TimeSpan.Zero),
                    "<section class=\"tournament-match-page\" data-match=\"3\"><ol class=\"tournament-events\"><li class=\"match-event\"><bdi>10'</bdi> هدف <bdi>علي</bdi></li></ol></section>")
                : null);
        }

        public Task<TournamentTeamView?> GetTeamAsync(int id, int teamId, string language, bool arabicDigits, CancellationToken ct) =>
            Task.FromResult<TournamentTeamView?>(id == 1 && teamId == 7 ? new TournamentTeamView(1, 7, "الأهلي", "<section class=\"tournament-team\"><h2><bdi>الأهلي</bdi></h2></section>", ["علي", "x</script><b>y"]) : null);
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
    public async Task Pages_style_the_lineups_and_the_squad_minutes_with_logical_properties_only()
    {
        var page = await Get("ar/tournaments");

        foreach (var selector in new[] { ".tournament-lineup", ".lineup-number", ".lineup-captain", ".lineup-minutes", ".squad-minutes", ".squad-apps", ".sub-off", ".sub-on" })
            page.Body.ShouldContain(selector);
        page.Body.ShouldNotContain("margin-left");
        page.Body.ShouldNotContain("padding-right");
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

    [Fact]
    public async Task A_team_page_describes_the_team_as_a_sports_team_with_its_squad_and_the_names_cannot_break_out_of_the_script()
    {
        var page = await Get("ar/tournaments/1/teams/7");

        var scripts = System.Text.RegularExpressions.Regex.Matches(page.Body, "<script type=\"application/ld\\+json\">(.*?)</script>", System.Text.RegularExpressions.RegexOptions.Singleline);
        scripts.Count.ShouldBe(1);
        using var json = System.Text.Json.JsonDocument.Parse(scripts[0].Groups[1].Value);
        var team = json.RootElement.EnumerateArray().First();
        team.GetProperty("@type").GetString().ShouldBe("SportsTeam");
        team.GetProperty("athlete").EnumerateArray().Select(p => p.GetProperty("name").GetString()).ShouldBe(["علي", "x</script><b>y"]);
        json.RootElement.EnumerateArray().Last().GetProperty("@type").GetString().ShouldBe("BreadcrumbList");
    }

    [Fact]
    public async Task A_match_page_names_the_teams_links_the_tournament_and_describes_the_match_as_a_sports_event()
    {
        var page = await Get("ar/tournaments/1/matches/3");

        page.Status.ShouldBe(200);
        page.ContentSecurityPolicy.ShouldBe(TournamentPages.Csp);
        page.Body.ShouldContain("<title>الأهلي – الزمالك &#183; دوري الصيف</title>");
        page.Body.ShouldContain("<a href=\"/ar/tournaments/1\">دوري الصيف</a>");
        page.Body.ShouldContain("tournament-events");
        page.Body.ShouldContain("<link rel=\"canonical\" href=\"/ar/tournaments/1/matches/3\">");
        var graph = System.Text.Json.Nodes.JsonNode.Parse(System.Text.RegularExpressions.Regex.Match(page.Body, "<script type=\"application/ld\\+json\">(.*?)</script>").Groups[1].Value)!.AsArray();
        graph[0]!["@type"]!.GetValue<string>().ShouldBe("SportsEvent");
        graph[0]!["url"]!.GetValue<string>().ShouldBe("https://news.example/ar/tournaments/1/matches/3");
        graph[0]!["startDate"]!.GetValue<string>().ShouldBe("2027-03-05T18:30:00Z");
        graph[0]!["sport"]!.GetValue<string>().ShouldBe("Soccer");
        graph[0]!["superEvent"]!["url"]!.GetValue<string>().ShouldBe("https://news.example/ar/tournaments/1");
        graph[1]!["itemListElement"]!.AsArray().Count.ShouldBe(3); // tournaments, the tournament, the match
    }

    [Fact]
    public async Task A_failing_module_is_a_503_on_a_match_page_too()
    {
        _tournaments.Failing = true;
        (await Get("ar/tournaments/1/matches/3")).Status.ShouldBe(503);
    }

    [Fact]
    public void The_score_of_a_match_with_both_teams_links_to_its_page_and_a_bye_or_an_open_match_stays_plain()
    {
        const string fragment =
            "<ol class=\"tournament-round\">" +
            "<li class=\"tournament-match\" id=\"match-3\" data-match=\"3\"><span class=\"match-home\"><bdi>الأهلي</bdi></span> <span class=\"match-score\"><bdi>2 - 1</bdi></span> <span class=\"match-away\"><bdi>الزمالك</bdi></span></li>" +
            "<li class=\"tournament-match\" id=\"match-4\" data-match=\"4\"><span class=\"match-home\"><bdi>الأهلي</bdi></span> <span class=\"match-vs\">ضد</span> <span class=\"match-away\"><bdi>الزمالك</bdi></span></li>" +
            "<li class=\"tournament-match\" id=\"match-5\" data-match=\"5\"><span class=\"match-home\"><bdi>الأهلي</bdi></span> <span class=\"match-bye\">يتأهل مباشرة</span></li>" +
            "<li class=\"tournament-match\" id=\"match-6\" data-match=\"6\"><span class=\"match-home\">الفائز من المواجهة 1</span> <span class=\"match-vs\">ضد</span> <span class=\"match-away\">الفائز من المواجهة 2</span></li>" +
            "</ol>";

        var linked = TournamentPages.LinkMatches(fragment, n => $"/ar/tournaments/1/matches/{n}");

        linked.ShouldContain("<a class=\"match-link\" href=\"/ar/tournaments/1/matches/3\"><span class=\"match-score\"><bdi>2 - 1</bdi></span></a>");
        linked.ShouldContain("<a class=\"match-link\" href=\"/ar/tournaments/1/matches/4\"><span class=\"match-vs\">ضد</span></a>");
        linked.ShouldNotContain("matches/5");
        linked.ShouldNotContain("matches/6");
        TournamentPages.LinkMatches(fragment, null).ShouldBe(fragment);
    }

    [Fact]
    public void The_match_answer_is_read_and_one_without_teams_a_number_or_html_is_not()
    {
        var page = TournamentMatchPage.Parse("""{"tournamentId":1,"tournamentName":"الدوري","number":3,"home":"الأهلي","away":"الزمالك","homeScore":2,"awayScore":1,"kickoffAt":"2027-03-05T18:30:00+00:00","html":"<section>x</section>"}""")!;
        (page.Number, page.HomeScore, page.AwayScore).ShouldBe((3, 2, 1));
        page.KickoffAt.ShouldNotBeNull();
        TournamentMatchPage.Parse("""{"tournamentId":1,"tournamentName":"الدوري","number":3,"home":"","away":"الزمالك","html":"<p>x</p>"}""").ShouldBeNull();
        TournamentMatchPage.Parse("""{"tournamentId":1,"tournamentName":"الدوري","number":0,"home":"a","away":"b","html":"<p>x</p>"}""").ShouldBeNull();
        TournamentMatchPage.Parse("""{"tournamentId":1,"tournamentName":"الدوري","number":3,"home":"a","away":"b","html":"<script>x</script>"}""").ShouldBeNull();
    }

    [Theory]
    [InlineData("ar/tournaments/2")]          // not published or unknown
    [InlineData("ar/tournaments/abc")]
    [InlineData("ar/tournaments/1/teams/99")] // not in the tournament
    [InlineData("ar/tournaments/1/other")]
    [InlineData("ar/tournaments/1/teams")]
    [InlineData("ar/tournaments/1/matches/99")] // no such match page
    [InlineData("ar/tournaments/1/matches/0")]
    [InlineData("ar/tournaments/1/matches/x")]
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

    [Fact]
    public void Each_scheduled_match_is_a_sports_event_of_its_own_with_its_teams_and_the_tournament_as_super_event()
    {
        var view = TournamentView.Parse("""
            {"id":1,"name":"الدوري","sport":"football","sections":{},"matches":[
              {"id":11,"number":3,"home":"الأهلي","away":"الزمالك","kickoffAt":"2027-03-05T18:30:00+00:00","homeScore":2,"awayScore":1},
              {"id":12,"home":"","away":"x","kickoffAt":"2027-03-06T18:30:00Z"},
              {"id":13,"home":"a","away":"b"}]}
            """);

        var graph = System.Text.Json.Nodes.JsonNode.Parse(TournamentPages.JsonLd("ar", view, "/ar/tournaments/1", "https://news.example"))!.AsArray();

        graph.Count.ShouldBe(3); // the tournament, its trail and the one complete match
        var match = graph[2]!;
        match["@type"]!.GetValue<string>().ShouldBe("SportsEvent");
        match["name"]!.GetValue<string>().ShouldBe("الأهلي – الزمالك");
        match["startDate"]!.GetValue<string>().ShouldBe("2027-03-05T18:30:00Z");
        match["homeTeam"]!["@type"]!.GetValue<string>().ShouldBe("SportsTeam");
        match["awayTeam"]!["name"]!.GetValue<string>().ShouldBe("الزمالك");
        match["sport"]!.GetValue<string>().ShouldBe("Soccer");
        match["url"]!.GetValue<string>().ShouldBe("https://news.example/ar/tournaments/1/matches/3"); // its own page; without a number it would be the anchor by id
        match["superEvent"]!["url"]!.GetValue<string>().ShouldBe("https://news.example/ar/tournaments/1");
    }

    [Fact]
    public void A_tournament_without_matches_data_has_only_the_tournament_and_its_trail_and_a_match_name_cannot_end_the_block()
    {
        TournamentPages.JsonLd("en", new TournamentView(1, "x", null, null, new Dictionary<string, string>()), "/en/tournaments/1", null)
            .ShouldBe(TournamentPages.JsonLd("en", new TournamentView(1, "x", null, null, new Dictionary<string, string>(), null, []), "/en/tournaments/1", null));

        var view = TournamentView.Parse("""{"id":1,"name":"x","matches":[{"id":1,"home":"</script><b>","away":"y","kickoffAt":"2027-01-01T00:00:00Z"}]}""");
        var json = TournamentPages.JsonLd("en", view, "/en/tournaments/1", null);

        json.ShouldNotContain("<");
        System.Text.Json.Nodes.JsonNode.Parse(json)!.AsArray().Count.ShouldBe(3);
    }
    private Task<SiteResponse> GetPost(string path, string publicId, bool enabled = true, string? reportPrefix = null) =>
        Samples.Pages(_source, tournaments: _tournaments,
                options: new SiteOptions { CacheSeconds = 0, Tournaments = { Enabled = enabled, ReportPrefix = reportPrefix ?? "match-reports" } })
            .GetAsync(new SiteRequest(path, BaseUrl: "https://news.example") { Host = "news.example" }, TestContext.Current.CancellationToken);

    [Fact]
    public async Task A_match_report_shows_its_match_and_links_the_tournament()
    {
        _source.Publish(Samples.Post("rep1", "تقرير", "/match-reports/report-ar", language: "ar"));

        var page = await GetPost("match-reports/report-ar", "rep1");

        page.Status.ShouldBe(200);
        page.Body.ShouldContain("<bdi>الأهلي</bdi> <span dir=\"ltr\">2–1</span> <bdi>الزمالك</bdi>");
        page.Body.ShouldContain("<a href=\"/ar/tournaments/1\"><bdi>دوري &lt;الصيف&gt;</bdi></a>");
        page.Body.ShouldNotContain("دوري <الصيف>");
        _tournaments.Asked.ShouldContain("report rep1 ar");
    }

    [Fact]
    public async Task A_post_that_is_not_a_report_or_that_no_match_links_gets_no_card_and_no_question()
    {
        _source.Publish(Samples.Post("p1"));
        _source.Publish(Samples.Post("other", "Other", "/match-reports/other"));

        (await GetPost("news/a-headline", "p1")).Body.ShouldNotContain("site-match");
        (await GetPost("match-reports/other", "other")).Body.ShouldNotContain("site-match");
        _tournaments.Asked.ShouldBe(["report other en"]);
    }

    [Fact]
    public async Task Switched_off_or_failing_the_report_page_is_shown_without_the_card()
    {
        _source.Publish(Samples.Post("rep1", "Report", "/match-reports/report"));

        (await GetPost("match-reports/report", "rep1", enabled: false)).Body.ShouldNotContain("site-match");
        _tournaments.Asked.ShouldBeEmpty();

        _tournaments.Failing = true;
        var page = await GetPost("match-reports/report", "rep1");
        page.Status.ShouldBe(200);
        page.Body.ShouldNotContain("site-match");
    }

    [Fact]
    public void The_report_match_answer_is_read_and_one_without_a_tournament_or_team_is_not()
    {
        TournamentReportMatch.Parse("""{"tournamentId":3,"tournamentName":"Cup","home":"A","away":"B","homeScore":null,"awayScore":null}""")
            .ShouldBe(new TournamentReportMatch(3, "Cup", "A", "B", null, null));
        TournamentReportMatch.Parse("""{"tournamentId":0,"tournamentName":"Cup","home":"A","away":"B"}""").ShouldBeNull();
        TournamentReportMatch.Parse("""{"tournamentId":3,"tournamentName":"Cup","home":"","away":"B"}""").ShouldBeNull();
    }
}
