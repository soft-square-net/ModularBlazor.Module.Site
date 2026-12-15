using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace soft.square.net.WebApi.Modules.Site.UseCases.Widgets;

/// <summary>
/// The Widgets module's public answer for a page (<c>GET /api/widgets/public/page</c>, anonymous, the tenant in
/// <c>X-Tenant</c>): the boxes the tenant put in the page's areas, as finished HTML. Throws
/// <see cref="Sources.SiteSourceException"/> when the module cannot answer; "not active for the tenant" (nothing mapped at the
/// route) is an answer: null.
/// </summary>
public interface IWidgetsSource
{
    /// <summary>
    /// The page's widgets; <see cref="WidgetsPage.None"/> when the module has none for it (404 problem "No widgets: …");
    /// null when the Widgets module is not active.
    /// </summary>
    Task<WidgetsPage?> GetPageAsync(WidgetsQuery query, CancellationToken ct);
}

/// <summary>The areas of the site's pages (the contract with the Widgets module; a closed list).</summary>
public static class WidgetAreas
{
    public const string HomeAfterList = "home.after-list";
    public const string HomeSidebar = "home.sidebar";
    public const string SectionSidebar = "section.sidebar";
    public const string TagSidebar = "tag.sidebar";
    public const string PostSidebar = "post.sidebar";
    public const string PostAfterBody = "post.after-body";

    public static IReadOnlySet<string> All { get; } = new HashSet<string>(StringComparer.Ordinal)
        { HomeAfterList, HomeSidebar, SectionSidebar, TagSidebar, PostSidebar, PostAfterBody };

    /// <summary>The sidebar of a kind of page: <c>home</c>, <c>section</c>, <c>tag</c> or <c>post</c>.</summary>
    public static string SidebarOf(string kind) => kind + ".sidebar";
}

/// <summary>What the Widgets module is asked for a page: its kind (<see cref="WidgetsQuery.Home"/> and the others), language and, for a post, its public id and section term.</summary>
public sealed record WidgetsQuery(string Kind, string Language, string? PublicId = null, string? Section = null)
{
    public const string Home = "home", SectionKind = "section", Tag = "tag", Post = "post";
}

/// <summary>
/// The widgets of one page: for each area it holds, the fragments of its widgets joined, in order. A fragment that could
/// run script or change the page's frame is dropped here, whatever the module sent (<see cref="IsSafe"/>).
/// </summary>
public sealed partial record WidgetsPage(int Version, IReadOnlyDictionary<string, string> Areas)
{
    /// <summary>A page without widgets.</summary>
    public static readonly WidgetsPage None = new(0, new Dictionary<string, string>());

    /// <summary>The most one fragment may hold (characters).</summary>
    public const int MaxFragment = 20_000;

    public bool IsEmpty => Areas.Count == 0;

    /// <summary>The area's HTML, or null when it holds nothing.</summary>
    public string? Html(string area) => Areas.TryGetValue(area, out var html) && html.Length > 0 ? html : null;

    /// <summary>
    /// The page from the module's JSON <c>{ version, areas: { "<area>": [ { id, type, html } ] } }</c>. Areas Site does not know
    /// and widgets with no usable HTML are left out. Throws <see cref="JsonException"/> when it is not a JSON object.
    /// </summary>
    public static WidgetsPage Parse(string json)
    {
        if (JsonNode.Parse(json) is not JsonObject root) throw new JsonException("The widgets answer is not a JSON object.");
        var version = root["version"] is JsonValue v && v.TryGetValue<int>(out var n) ? n : 0;
        var areas = new Dictionary<string, string>(StringComparer.Ordinal);
        if (root["areas"] is JsonObject given)
            foreach (var (name, items) in given)
            {
                if (!WidgetAreas.All.Contains(name) || items is not JsonArray list) continue;
                var html = string.Concat(list.OfType<JsonObject>()
                    .Select(w => w["html"] is JsonValue h && h.TryGetValue<string>(out var s) ? s : null)
                    .Where(s => s is { Length: > 0 } && IsSafe(s)));
                if (html.Length > 0) areas[name] = html;
            }
        return areas.Count == 0 ? None : new WidgetsPage(version, areas);
    }

    /// <summary>
    /// False for a fragment that is too long, or holds a script, style, frame, form or other element that is not content, an
    /// event handler, a <c>javascript:</c> address or a comment. The module renders encoded text and links, so none is expected.
    /// </summary>
    public static bool IsSafe(string html) =>
        html.Length <= MaxFragment && !Unsafe().IsMatch(html);

    [GeneratedRegex(@"<\s*(script|style|iframe|frame|object|embed|link|meta|base|form|svg|math|template|noscript)\b|<!--|\bon[a-z]+\s*=|(java|vb)script\s*:|data\s*:\s*text/html",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]
    private static partial Regex Unsafe();
}

/// <summary>Widgets on the public pages (<c>Site:Widgets:*</c>).</summary>
public sealed class WidgetsOptions
{
    /// <summary>False: no tenant's pages show widgets, whatever its Widgets module says.</summary>
    public bool Enabled { get; set; } = true;
}
