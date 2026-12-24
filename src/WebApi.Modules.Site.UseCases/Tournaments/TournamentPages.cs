using System.Net;
using System.Text;
using soft.square.net.WebApi.Modules.Site.UseCases.Pages;

namespace soft.square.net.WebApi.Modules.Site.UseCases.Tournaments;

/// <summary>
/// The pages of the Tournament module on the public site: the list, a tournament and a team. Each is a whole HTML document
/// around the module's fragments; every value of Site's own is encoded, there is no script, and the page is
/// <c>dir="rtl"</c> for Arabic so columns, tables and the bracket mirror (logical CSS properties only).
/// </summary>
public static class TournamentPages
{
    public const string Csp = DefaultTemplate.PageCsp;

    private const string Css =
        "body{margin:0;font:1rem/1.6 system-ui,-apple-system,'Segoe UI',Tahoma,Arial,sans-serif;color:#1b1b1b;background:#fff}" +
        "main{max-width:60rem;margin-inline:auto;padding:1.25rem 1rem}h1{font-size:1.8rem;margin-block:0 .25rem}h2{font-size:1.3rem;margin-block:1.5rem .5rem}" +
        "h3,h4,h5{margin-block:1rem .25rem}.meta{color:#555}nav a{margin-inline-end:1rem}" +
        "table{border-collapse:collapse;width:100%;margin-block:.5rem}caption{text-align:start;font-weight:600;padding-block:.25rem}" +
        "th,td{border:1px solid #ccc;padding:.3rem .5rem;text-align:start}thead th{background:#f3f3f3}td{font-variant-numeric:tabular-nums}" +
        "ol.tournament-round,.tournament-teams ul,ul.tournament-list{list-style:none;padding:0;margin:0}.tournament-match{padding:.3rem 0;border-block-end:1px solid #eee}" +
        ".match-score{font-weight:700;margin-inline:.5rem}.match-vs,.match-leg,.match-pens{color:#666;margin-inline:.5rem}" +
        ".tournament-rounds{display:flex;gap:1rem;overflow-x:auto;align-items:stretch}.tournament-round-column{flex:1 0 13rem;display:flex;flex-direction:column;justify-content:space-around}" +
        ".tournament-round-column .tournament-match{border:1px solid #ccc;border-radius:.4rem;padding:.4rem .6rem;margin-block:.4rem;background:#fafafa}" +
        ".tournament-lineup{border:1px solid #ddd;border-radius:.5rem;padding:.25rem 1rem .75rem;margin-block:.75rem;background:#fafafa}.tournament-lineup h4{margin-block:.5rem .25rem;font-size:1.1rem}" +
        ".tournament-lineup ul,.tournament-lineup ol{list-style:none;padding:0;margin:0}.tournament-lineup li{display:flex;flex-wrap:wrap;align-items:baseline;gap:.25rem .4rem;padding:.2rem 0;border-block-end:1px dotted #ddd}" +
        ".lineup-number,.squad-number{display:inline-block;min-inline-size:1.8rem;text-align:center;font-weight:700;font-variant-numeric:tabular-nums}.lineup-captain{font-weight:700;color:#8a5200}" +
        ".lineup-minutes,.squad-minutes,.squad-apps,.squad-position{color:#666;font-size:.85rem;margin-inline-start:.4rem}.tournament-lineup .lineup-minutes{margin-inline-start:auto}.lineup-bench li{color:#444}" +
        ".sub-off{color:#b3261e}.sub-on{color:#1e7a34}" +
        "@media (prefers-color-scheme:dark){body{color:#eee;background:#121212}.meta,.match-vs{color:#aaa}a{color:#8ab4f8}th,td,.tournament-match{border-color:#444}thead th{background:#222}.tournament-round-column .tournament-match{background:#1c1c1c}.tournament-lineup{background:#1c1c1c;border-color:#444}.tournament-lineup li{border-color:#444}.lineup-minutes,.squad-minutes,.squad-apps,.squad-position,.lineup-bench li{color:#aaa}.lineup-captain{color:#f0b35a}.sub-off{color:#f2877f}.sub-on{color:#7fd48f}}";

    private static string E(string? value) => WebUtility.HtmlEncode(value ?? "");

    public static bool IsArabic(string culture) => culture.StartsWith("ar", StringComparison.OrdinalIgnoreCase);

    private static string Text(string culture, string ar, string en) => IsArabic(culture) ? ar : en;

    private static StringBuilder Open(string culture, string title, string homeHref, string listHref, string? canonical, string? jsonLd = null)
    {
        var html = new StringBuilder("<!doctype html><html lang=\"").Append(E(culture)).Append("\" dir=\"").Append(SiteText.DirectionOf(culture)).Append("\"><head><meta charset=\"utf-8\">")
            .Append("<meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"><title>").Append(E(title)).Append("</title>");
        if (canonical is not null) html.Append("<link rel=\"canonical\" href=\"").Append(E(canonical)).Append("\">");
        if (jsonLd is not null) html.Append("<script type=\"application/ld+json\">").Append(jsonLd).Append("</script>");
        html.Append("<style>").Append(Css).Append("</style></head><body><main><nav><a href=\"").Append(E(homeHref)).Append("\">").Append(E(Text(culture, "الرئيسية", "Home")))
            .Append("</a><a href=\"").Append(E(listHref)).Append("\">").Append(E(Text(culture, "البطولات", "Tournaments"))).Append("</a></nav>");
        return html;
    }

    private static string Close(StringBuilder html) => html.Append("</main></body></html>").ToString();

    /// <param name="listHref">The tournaments' list address, encoded (also the base of each tournament's address).</param>
    public static string List(string culture, TournamentList list, string homeHref, string listHref, string? nextHref, string? previousHref)
    {
        var title = Text(culture, "البطولات", "Tournaments");
        var html = Open(culture, title, homeHref, listHref, listHref).Append("<h1>").Append(E(title)).Append("</h1><ul class=\"tournament-list\">");
        foreach (var t in list.Items)
        {
            html.Append("<li><h2><a href=\"").Append(E($"{listHref}/{t.Id}")).Append("\">").Append(E(t.Name)).Append("</a></h2>");
            var dates = string.Join(" – ", new[] { t.StartsOn, t.EndsOn }.Where(d => d is not null).Select(d => d!.Value.ToString("yyyy-MM-dd")));
            html.Append("<p class=\"meta\">").Append(E(Text(culture, $"{t.TeamCount} فريقًا", $"{t.TeamCount} teams"))).Append(dates.Length > 0 ? " · " + E(dates) : "").Append("</p></li>");
        }
        html.Append("</ul>");
        if (list.Items.Count == 0) html.Append("<p>").Append(E(Text(culture, "لا توجد بطولات منشورة.", "No published tournaments."))).Append("</p>");
        if (previousHref is not null) html.Append("<a rel=\"prev\" href=\"").Append(E(previousHref)).Append("\">").Append(E(Text(culture, "السابق", "Previous"))).Append("</a> ");
        if (nextHref is not null) html.Append("<a rel=\"next\" href=\"").Append(E(nextHref)).Append("\">").Append(E(Text(culture, "التالي", "Next"))).Append("</a>");
        return Close(html);
    }

    /// <param name="teamHref">Builds a team's address (encoded) from its id; the module's <c>data-team</c> attributes mark where.</param>
    /// <param name="matchHref">Builds a match page's address (encoded) from its number; the score (or "vs") of each match with both teams known links to it. Null: no links.</param>
    public static string Tournament(string culture, TournamentView view, string homeHref, string listHref, string canonical, Func<int, string> teamHref, string? baseUrl = null,
        Func<int, string>? matchHref = null)
    {
        var html = Open(culture, view.Name, homeHref, listHref, canonical, JsonLd(culture, view, canonical, baseUrl)).Append("<h1>").Append(E(view.Name)).Append("</h1>");
        var dates = string.Join(" – ", new[] { view.StartsOn, view.EndsOn }.Where(d => d is not null).Select(d => d!.Value.ToString("yyyy-MM-dd")));
        if (dates.Length > 0) html.Append("<p class=\"meta\">").Append(E(dates)).Append("</p>");
        foreach (var name in TournamentView.Order)
            if (view.Sections.TryGetValue(name, out var fragment)) html.Append(LinkMatches(LinkTeams(fragment, teamHref), matchHref));
        return Close(html);
    }

    public static string Team(string culture, TournamentTeamView team, string tournamentName, string homeHref, string listHref, string tournamentHref, string canonical,
        string? baseUrl = null, string? sport = null)
    {
        string Abs(string path) => baseUrl is null ? path : baseUrl.TrimEnd('/') + path;
        var node = new System.Text.Json.Nodes.JsonObject
        {
            ["@context"] = "https://schema.org", ["@type"] = "SportsTeam", ["name"] = team.Name, ["inLanguage"] = culture, ["url"] = Abs(canonical),
        };
        if (SchemaSport(sport) is { } schemaSport) node["sport"] = schemaSport;
        if (team.Squad is { Count: > 0 } squad)
            node["athlete"] = new System.Text.Json.Nodes.JsonArray([.. squad.Select(n => (System.Text.Json.Nodes.JsonNode)new System.Text.Json.Nodes.JsonObject { ["@type"] = "Person", ["name"] = n })]);
        var crumbs = new System.Text.Json.Nodes.JsonObject
        {
            ["@context"] = "https://schema.org", ["@type"] = "BreadcrumbList",
            ["itemListElement"] = new System.Text.Json.Nodes.JsonArray(
                Crumb(1, Text(culture, "البطولات", "Tournaments"), Abs(listHref)), Crumb(2, tournamentName, Abs(tournamentHref)), Crumb(3, team.Name, Abs(canonical))),
        };
        var html = Open(culture, $"{team.Name} · {tournamentName}", homeHref, listHref, canonical, new System.Text.Json.Nodes.JsonArray(node, crumbs).ToJsonString())
            .Append("<p class=\"meta\"><a href=\"").Append(E(tournamentHref)).Append("\">").Append(E(tournamentName)).Append("</a></p>").Append(team.Html);
        return Close(html);
    }

    /// <summary>
    /// One match's own page: both teams and the score in the title, a link up to the tournament, the module's match HTML, and the match as a
    /// schema.org <c>SportsEvent</c> (teams as <c>SportsTeam</c>, <c>startDate</c> the kickoff in UTC when scheduled, <c>superEvent</c> the tournament) with its breadcrumbs.
    /// </summary>
    public static string Match(string culture, TournamentMatchPage match, string homeHref, string listHref, string tournamentHref, string canonical, string? baseUrl, string? sport)
    {
        string Abs(string path) => baseUrl is null ? path : baseUrl.TrimEnd('/') + path;
        var title = $"{match.Home} – {match.Away} · {match.TournamentName}";
        var node = new System.Text.Json.Nodes.JsonObject
        {
            ["@context"] = "https://schema.org", ["@type"] = "SportsEvent", ["name"] = $"{match.Home} – {match.Away}", ["inLanguage"] = culture, ["url"] = Abs(canonical),
            ["eventStatus"] = "https://schema.org/EventScheduled",
            ["homeTeam"] = new System.Text.Json.Nodes.JsonObject { ["@type"] = "SportsTeam", ["name"] = match.Home },
            ["awayTeam"] = new System.Text.Json.Nodes.JsonObject { ["@type"] = "SportsTeam", ["name"] = match.Away },
            ["superEvent"] = new System.Text.Json.Nodes.JsonObject { ["@type"] = "SportsEvent", ["name"] = match.TournamentName, ["url"] = Abs(tournamentHref) },
        };
        if (match.KickoffAt is { } kickoff) node["startDate"] = kickoff.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture);
        if (SchemaSport(sport) is { } schemaSport) node["sport"] = schemaSport;
        var crumbs = new System.Text.Json.Nodes.JsonObject
        {
            ["@context"] = "https://schema.org", ["@type"] = "BreadcrumbList",
            ["itemListElement"] = new System.Text.Json.Nodes.JsonArray(
                Crumb(1, Text(culture, "البطولات", "Tournaments"), Abs(listHref)), Crumb(2, match.TournamentName, Abs(tournamentHref)), Crumb(3, $"{match.Home} – {match.Away}", Abs(canonical))),
        };
        var jsonLd = new System.Text.Json.Nodes.JsonArray(node, crumbs).ToJsonString();
        var html = Open(culture, title, homeHref, listHref, canonical, jsonLd)
            .Append("<h1><bdi>").Append(E(match.Home)).Append("</bdi> – <bdi>").Append(E(match.Away)).Append("</bdi></h1>")
            .Append("<p class=\"meta\"><a href=\"").Append(E(tournamentHref)).Append("\">").Append(E(match.TournamentName)).Append("</a></p>").Append(match.Html);
        return Close(html);
    }

    /// <summary>
    /// Links the score (or "vs") of each match item whose two teams are named (the module's <c>&lt;li class="tournament-match" id="match-N"&gt;</c>, both
    /// sides in <c>&lt;bdi&gt;</c>) to that match's page. A bye, or a match waiting for its teams, has no page and stays plain.
    /// </summary>
    public static string LinkMatches(string fragment, Func<int, string>? matchHref) =>
        matchHref is null ? fragment : System.Text.RegularExpressions.Regex.Replace(fragment,
            "(<li class=\"tournament-match\" id=\"match-(\\d{1,9})\" data-match=\"\\2\">(?:(?!</li>).)*?<span class=\"match-home\"><bdi>(?:(?!</li>).)*?)(<span class=\"match-(?:score|vs)(?: [a-z -]+)?\">(?:(?!</span>).)*</span>)((?:(?!</li>).)*?<span class=\"match-away\"><bdi>)",
            m => m.Groups[1].Value + "<a class=\"match-link\" href=\"" + E(matchHref(int.Parse(m.Groups[2].Value))) + "\">" + m.Groups[3].Value + "</a>" + m.Groups[4].Value,
            System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromMilliseconds(500));

    /// <summary>
    /// The tournament as a schema.org <c>SportsEvent</c> (name, sport, dates, language, address) and its <c>BreadcrumbList</c>, as the
    /// text of a JSON-LD block. System.Text.Json escapes <c>&lt;</c>, <c>&gt;</c> and <c>&amp;</c>, so no value can end the block.
    /// Each scheduled match is a <c>SportsEvent</c> of its own (<c>superEvent</c> is the tournament, its teams are <c>SportsTeam</c>s, its
    /// <c>startDate</c> the kickoff in UTC); a match without a kickoff has none. Addresses are absolute only when the site's address is known.
    /// </summary>
    public static string JsonLd(string culture, TournamentView view, string canonical, string? baseUrl)
    {
        string Abs(string path) => baseUrl is null ? path : baseUrl.TrimEnd('/') + path;
        var tournament = new System.Text.Json.Nodes.JsonObject
        {
            ["@context"] = "https://schema.org", ["@type"] = "SportsEvent", ["name"] = view.Name, ["inLanguage"] = culture, ["url"] = Abs(canonical),
        };
        if (SchemaSport(view.Sport) is { } sport) tournament["sport"] = sport;
        if (view.StartsOn is { } start) tournament["startDate"] = start.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        if (view.EndsOn is { } end) tournament["endDate"] = end.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var list = canonical[..canonical.LastIndexOf('/')];
        var crumbs = new System.Text.Json.Nodes.JsonObject
        {
            ["@context"] = "https://schema.org", ["@type"] = "BreadcrumbList",
            ["itemListElement"] = new System.Text.Json.Nodes.JsonArray(
                Crumb(1, Text(culture, "البطولات", "Tournaments"), Abs(list)), Crumb(2, view.Name, Abs(canonical))),
        };
        var graph = new System.Text.Json.Nodes.JsonArray(tournament, crumbs);
        foreach (var match in view.Matches ?? [])
        {
            if (match.KickoffAt is not { } kickoff) continue;
            var node = new System.Text.Json.Nodes.JsonObject
            {
                ["@context"] = "https://schema.org", ["@type"] = "SportsEvent", ["name"] = $"{match.Home} – {match.Away}", ["inLanguage"] = culture,
                ["url"] = Abs(match.Number > 0 ? $"{canonical}/matches/{match.Number}" : $"{canonical}#match-{match.Id}"), ["startDate"] = kickoff.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture),
                ["eventStatus"] = "https://schema.org/EventScheduled",
                ["homeTeam"] = new System.Text.Json.Nodes.JsonObject { ["@type"] = "SportsTeam", ["name"] = match.Home },
                ["awayTeam"] = new System.Text.Json.Nodes.JsonObject { ["@type"] = "SportsTeam", ["name"] = match.Away },
                ["superEvent"] = new System.Text.Json.Nodes.JsonObject { ["@type"] = "SportsEvent", ["name"] = view.Name, ["url"] = Abs(canonical) },
            };
            if (SchemaSport(view.Sport) is { } matchSport) node["sport"] = matchSport;
            graph.Add(node);
        }
        return graph.ToJsonString();
    }

    private static System.Text.Json.Nodes.JsonObject Crumb(int position, string name, string url) =>
        new() { ["@type"] = "ListItem", ["position"] = position, ["name"] = name, ["item"] = url };

    private static string? SchemaSport(string? sport) => sport?.ToLowerInvariant() switch
    {
        "football" or "soccer" => "Soccer",
        "basketball" => "Basketball",
        "handball" => "Handball",
        "volleyball" => "Volleyball",
        _ => null,
    };

    /// <summary>
    /// The module's fragments name teams as <c>&lt;bdi&gt;Name&lt;/bdi&gt;</c> inside an element with <c>data-team="id"</c> (a list item or a
    /// table row): that name becomes a link to the team's page. Only the first name of each such element is linked.
    /// </summary>
    internal static string LinkTeams(string fragment, Func<int, string> teamHref) =>
        System.Text.RegularExpressions.Regex.Replace(fragment, "(<(?:li|tr) data-team=\"(\\d{1,9})\">(?:<td>[^<]*</td>)?(?:<th scope=\"row\">)?)<bdi>([^<]*)</bdi>",
            m => m.Groups[1].Value + "<a href=\"" + E(teamHref(int.Parse(m.Groups[2].Value))) + "\"><bdi>" + m.Groups[3].Value + "</bdi></a>",
            System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromMilliseconds(500));
}
