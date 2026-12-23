using System.Text.Json;
using System.Text.Json.Nodes;
using soft.square.net.WebApi.Modules.Site.UseCases.Widgets;

namespace soft.square.net.WebApi.Modules.Site.UseCases.Tournaments;

/// <summary>
/// The Tournament module's anonymous public API (<c>/api/tournament/public</c>, tenant in <c>X-Tenant</c>). Every method returns
/// null when the module is not active for the tenant or the tournament is not published; throws
/// <see cref="Sources.SiteSourceException"/> when the module cannot answer (the site then answers 503).
/// </summary>
public interface ITournamentsSource
{
    Task<TournamentList?> ListAsync(string language, int page, CancellationToken ct);
    Task<TournamentView?> GetAsync(int id, string language, bool arabicDigits, CancellationToken ct);
    Task<TournamentTeamView?> GetTeamAsync(int id, int teamId, string language, bool arabicDigits, CancellationToken ct);

    /// <summary>One match of a published tournament, by its number; null when there is no such page (a draft, an unknown number, a bye, teams not known yet).</summary>
    Task<TournamentMatchPage?> GetMatchAsync(int id, int number, string language, bool arabicDigits, CancellationToken ct);

    /// <summary>The match a post is the report of (the post's public id), or null when no published tournament's match links it.</summary>
    Task<TournamentReportMatch?> GetReportMatchAsync(string reportPublicId, string language, CancellationToken ct);
}

/// <summary>The match a report post is about: its tournament, both teams (named in the page's language) and the score once it is finished.</summary>
public sealed record TournamentReportMatch(int TournamentId, string TournamentName, string Home, string Away, int? HomeScore, int? AwayScore)
{
    /// <summary>The module's JSON <c>{ tournamentId, tournamentName, home, away, homeScore, awayScore }</c>; null when it names no tournament or team.</summary>
    public static TournamentReportMatch? Parse(string json)
    {
        var root = JsonNode.Parse(json) as JsonObject ?? throw new JsonException("The report match answer is not a JSON object.");
        var match = new TournamentReportMatch(TournamentView.Int(root, "tournamentId"), TournamentView.Str(root, "tournamentName"),
            TournamentView.Str(root, "home"), TournamentView.Str(root, "away"),
            root["homeScore"] is JsonValue h && h.TryGetValue<int>(out var hs) ? hs : null,
            root["awayScore"] is JsonValue a && a.TryGetValue<int>(out var aws) ? aws : null);
        return match.TournamentId > 0 && match.TournamentName.Length > 0 && match.Home.Length > 0 && match.Away.Length > 0 ? match : null;
    }
}

public sealed record TournamentListItem(int Id, string Name, string Sport, DateOnly? StartsOn, DateOnly? EndsOn, int TeamCount);

public sealed record TournamentList(IReadOnlyList<TournamentListItem> Items, int Page, int PageSize, int Total);

/// <summary>A scheduled match of a tournament, as data: both teams (named in the page's language), the kickoff, the score once it is finished.</summary>
public sealed record TournamentMatchView(int Id, string Home, string Away, DateTimeOffset? KickoffAt, int? HomeScore, int? AwayScore, int Number = 0);

/// <summary>A published tournament: its name and the module's finished HTML fragments by name (already checked as safe).</summary>
public sealed record TournamentView(int Id, string Name, DateOnly? StartsOn, DateOnly? EndsOn, IReadOnlyDictionary<string, string> Sections, string? Sport = null,
    IReadOnlyList<TournamentMatchView>? Matches = null)
{
    /// <summary>The order the sections are shown in.</summary>
    public static readonly string[] Order = ["standings", "bracket", "fixtures", "teams"];

    /// <summary>The module's JSON <c>{ id, name, startsOn, endsOn, sections }</c>; a section that is not safe HTML is left out.</summary>
    public static TournamentView Parse(string json)
    {
        var root = JsonNode.Parse(json) as JsonObject ?? throw new JsonException("The tournament answer is not a JSON object.");
        var sections = new Dictionary<string, string>(StringComparer.Ordinal);
        if (root["sections"] is JsonObject given)
            foreach (var (name, html) in given)
                if (html is JsonValue v && v.TryGetValue<string>(out var s) && s.Length > 0 && WidgetsPage.IsSafe(s)) sections[name] = s;
        return new TournamentView(Int(root, "id"), Str(root, "name"), Date(root, "startsOn"), Date(root, "endsOn"), sections, Str(root, "sport") is { Length: > 0 } sport ? sport : null, ReadMatches(root));
    }

    /// <summary>The most scheduled matches kept per page (structured data for more would be a page of its own).</summary>
    public const int MaxMatches = 200;

    private static IReadOnlyList<TournamentMatchView> ReadMatches(JsonObject root) =>
        root["matches"] is JsonArray list
            ? [.. list.OfType<JsonObject>()
                .Select(o => new TournamentMatchView(Int(o, "id"), Str(o, "home"), Str(o, "away"), Instant(o, "kickoffAt"), Score(o, "homeScore"), Score(o, "awayScore"), Int(o, "number")))
                .Where(m => m.Home.Length > 0 && m.Away.Length > 0 && m.KickoffAt is not null).Take(MaxMatches)]
            : [];

    internal static DateTimeOffset? Instant(JsonObject o, string key) =>
        o[key] is JsonValue v && v.TryGetValue<string>(out var s)
        && DateTimeOffset.TryParse(s, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var at) ? at : null;

    internal static int? Score(JsonObject o, string key) => o[key] is JsonValue v && v.TryGetValue<int>(out var n) ? n : null;

    internal static int Int(JsonObject o, string key) => o[key] is JsonValue v && v.TryGetValue<int>(out var n) ? n : 0;
    internal static string Str(JsonObject o, string key) => o[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";
    internal static DateOnly? Date(JsonObject o, string key) => o[key] is JsonValue v && v.TryGetValue<string>(out var s) && DateOnly.TryParse(s, out var d) ? d : null;
}

/// <summary>One team's page in a published tournament.</summary>
public sealed record TournamentTeamView(int TournamentId, int TeamId, string Name, string Html, IReadOnlyList<string>? Squad = null)
{
    public static TournamentTeamView Parse(string json)
    {
        var root = JsonNode.Parse(json) as JsonObject ?? throw new JsonException("The team answer is not a JSON object.");
        var html = TournamentView.Str(root, "html");
        return new TournamentTeamView(TournamentView.Int(root, "tournamentId"), TournamentView.Int(root, "teamId"), TournamentView.Str(root, "name"),
            WidgetsPage.IsSafe(html) ? html : "", Names(root["squad"] as JsonArray));
    }

    /// <summary>The names of the squad's players, as the module lists them (names only), at most 60.</summary>
    private static IReadOnlyList<string> Names(JsonArray? squad) =>
        squad is null ? [] : [.. squad.OfType<JsonObject>().Select(p => TournamentView.Str(p, "name").Trim()).Where(n => n.Length is > 0 and <= 200).Take(60)];
}

/// <summary>One match's own page: both teams (in the page's language), the score once played, the kickoff, and the module's finished HTML (the match line, its goals and cards).</summary>
public sealed record TournamentMatchPage(int TournamentId, string TournamentName, int Number, string Home, string Away, int? HomeScore, int? AwayScore, DateTimeOffset? KickoffAt, string Html)
{
    public static TournamentMatchPage? Parse(string json)
    {
        var root = JsonNode.Parse(json) as JsonObject ?? throw new JsonException("The match answer is not a JSON object.");
        var html = TournamentView.Str(root, "html");
        var page = new TournamentMatchPage(TournamentView.Int(root, "tournamentId"), TournamentView.Str(root, "tournamentName"), TournamentView.Int(root, "number"),
            TournamentView.Str(root, "home"), TournamentView.Str(root, "away"), TournamentView.Score(root, "homeScore"), TournamentView.Score(root, "awayScore"),
            TournamentView.Instant(root, "kickoffAt"), WidgetsPage.IsSafe(html) ? html : "");
        return page.TournamentId > 0 && page.Number > 0 && page.TournamentName.Length > 0 && page.Home.Length > 0 && page.Away.Length > 0 && page.Html.Length > 0 ? page : null;
    }
}

/// <summary>The list answer <c>{ items: [ { id, name, sport, startsOn, endsOn, teamCount } ], page, pageSize, total }</c>.</summary>
public static class TournamentListJson
{
    public static TournamentList Parse(string json)
    {
        var root = JsonNode.Parse(json) as JsonObject ?? throw new JsonException("The tournament list is not a JSON object.");
        var items = root["items"] is JsonArray list
            ? list.OfType<JsonObject>().Select(o => new TournamentListItem(TournamentView.Int(o, "id"), TournamentView.Str(o, "name"), TournamentView.Str(o, "sport"),
                TournamentView.Date(o, "startsOn"), TournamentView.Date(o, "endsOn"), TournamentView.Int(o, "teamCount"))).ToList()
            : [];
        return new TournamentList(items, TournamentView.Int(root, "page"), TournamentView.Int(root, "pageSize"), TournamentView.Int(root, "total"));
    }
}

/// <summary>Tournament pages on the public site (<c>Site:Tournaments:*</c>).</summary>
public sealed class TournamentsOptions
{
    /// <summary>False (the default): no tournament pages; their addresses are ordinary ones.</summary>
    public bool Enabled { get; set; }

    /// <summary>The address folder after the language: <c>/ar/tournaments</c>.</summary>
    public string Prefix { get; set; } = "tournaments";

    /// <summary>
    /// The URL prefix of the match report post kind (<c>post.match-report</c>): a post at an address under it shows the match
    /// it reports, with a link to its tournament. Empty: no match card on any post.
    /// </summary>
    public string ReportPrefix { get; set; } = "match-reports";

    /// <summary>Show Arabic-Indic digits (٠١٢) on Arabic pages.</summary>
    public bool ArabicDigits { get; set; }
}
