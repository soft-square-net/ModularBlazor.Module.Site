using System.Text.Json;

namespace soft.square.net.WebApi.Modules.Site.UseCases.Templates;

/// <summary>
/// The SiteTemplates module's public answer for a kind of page (<c>GET /api/sitetemplates/public/page</c>, anonymous, the
/// tenant in <c>X-Tenant</c>): rows of regions. Throws <see cref="Sources.SiteSourceException"/> when the module cannot
/// answer; "not active for the tenant" is an answer: null.
/// </summary>
public interface ISiteTemplatesSource
{
    /// <summary>
    /// The page's template; <see cref="PageLayout.None"/> when the module has none for it (404 problem "No template: …");
    /// null when the module is not active.
    /// </summary>
    Task<PageLayout?> GetPageAsync(string kind, string language, CancellationToken ct);

    /// <summary>
    /// The main menu (<c>GET /api/sitetemplates/public/menu</c>); <see cref="SiteMenu.None"/> itself when none was made (404
    /// problem "No menu: …"); null when the module is not active, or is one from before menus.
    /// </summary>
    Task<SiteMenu?> GetMenuAsync(string language, CancellationToken ct);
}

/// <summary>The page kinds a template can be made for (the contract with the SiteTemplates module).</summary>
public static class TemplateKinds
{
    public const string Home = "home", Section = "section", Tag = "tag", Author = "author", PostKind = "kind";

    /// <summary>A post without a design of its own: the template's main region is the article.</summary>
    public const string Post = "post";
}

public static class RegionTypes
{
    public const string Main = "main", Posts = "posts", Widgets = "widgets", Text = "text";
}

public static class RegionSources
{
    /// <summary>The posts of the page itself: of the section, topic, author or post kind it is about.</summary>
    public const string Page = "page";
}

/// <summary>One region: what it shows and how wide it is, in twelfths.</summary>
/// <param name="Source">A <c>posts</c> region's <c>latest</c>, <c>term</c>, <c>kind</c>, <c>concept</c> or <see cref="RegionSources.Page"/>.</param>
/// <param name="Block">How a list's posts are laid out (<see cref="Pages.ListBlocks"/>); null: each in its display.</param>
/// <param name="Value">The term, kind or concept of <paramref name="Source"/>.</param>
public sealed record LayoutRegion(string Type, int Width, string? Display = null, int? Limit = null, string? Source = null,
    string? Value = null, string? Area = null, string? Title = null, string? Text = null, string? Block = null);

/// <summary>A kind of page's template in one language. It always has exactly one <c>main</c> region, or no rows.</summary>
/// <param name="Sections">
/// Of the section pages' layout: the sections with a layout of their own, by slug, used there instead of
/// <paramref name="Rows"/> (the default, which may have no rows).
/// </param>
public sealed record PageLayout(IReadOnlyList<IReadOnlyList<LayoutRegion>> Rows, IReadOnlyDictionary<string, PageLayout>? Sections = null)
{
    /// <summary>A page without a template.</summary>
    public static readonly PageLayout None = new([]);

    public const int MaxRegions = 12;
    public const int MaxPosts = 20;
    public const int MaxSections = 100;

    public bool IsEmpty => Rows.Count == 0;

    /// <summary>The layout of one section: its own, else the default.</summary>
    public PageLayout For(string? section) => section is not null && Sections?.GetValueOrDefault(section) is { } own ? own : this;

    public LayoutRegion? Main => Rows.SelectMany(r => r).FirstOrDefault(r => r.Type == RegionTypes.Main);

    /// <summary>
    /// The template from the module's JSON <c>{ version, kind, rows: [ { regions: [ … ] } ], sections: { slug: rows } }</c>. Regions Site does not
    /// know are left out and numbers are bounded, whatever the module sent; a template without exactly one main region is
    /// no template. Throws <see cref="JsonException"/> when it is not a JSON object.
    /// </summary>
    public static PageLayout Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object) throw new JsonException("The template answer is not a JSON object.");
        var layout = Layout(Array(root, "rows"));
        if (!root.TryGetProperty("sections", out var own) || own.ValueKind != JsonValueKind.Object) return layout;
        var sections = new Dictionary<string, PageLayout>(StringComparer.Ordinal);
        foreach (var section in own.EnumerateObject().Take(MaxSections))
            if (section.Value.ValueKind == JsonValueKind.Array && Layout(section.Value.EnumerateArray()) is { IsEmpty: false } its)
                sections[section.Name] = its;
        return sections.Count > 0 ? new PageLayout(layout.Rows, sections) : layout;
    }

    private static PageLayout Layout(IEnumerable<JsonElement> from)
    {
        var rows = new List<IReadOnlyList<LayoutRegion>>();
        var count = 0;
        foreach (var row in from)
        {
            var regions = new List<LayoutRegion>();
            foreach (var region in Array(row, "regions"))
            {
                if (count == MaxRegions) break;
                if (Region(region) is not { } known) continue;
                regions.Add(known);
                count++;
            }
            if (regions.Count > 0) rows.Add(regions);
        }
        return rows.SelectMany(r => r).Count(r => r.Type == RegionTypes.Main) == 1 ? new PageLayout(rows) : None;
    }

    private static LayoutRegion? Region(JsonElement region)
    {
        var type = String(region, "type");
        if (type is not (RegionTypes.Main or RegionTypes.Posts or RegionTypes.Widgets or RegionTypes.Text)) return null;
        var source = region.ValueKind == JsonValueKind.Object && region.TryGetProperty("source", out var s) ? s : default;
        var limit = region.TryGetProperty("limit", out var l) && l.ValueKind == JsonValueKind.Number && l.TryGetInt32(out var n)
            ? Math.Clamp(n, 1, type == RegionTypes.Main ? 100 : MaxPosts)
            : (int?)null;
        var width = region.TryGetProperty("width", out var w) && w.ValueKind == JsonValueKind.Number && w.TryGetInt32(out var t)
            ? Math.Clamp(t, 1, 12)
            : 12;
        return new LayoutRegion(type, width, String(region, "display"), limit, String(source, "kind"), String(source, "value"),
            String(region, "area"), String(region, "title"), String(region, "text"),
            type is RegionTypes.Main or RegionTypes.Posts && String(region, "block") is { } block && Pages.ListBlocks.IsKnown(block) ? block : null);
    }

    private static IEnumerable<JsonElement> Array(JsonElement node, string name) =>
        node.ValueKind == JsonValueKind.Object && node.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray()
            : [];

    private static string? String(JsonElement node, string name) =>
        node.ValueKind == JsonValueKind.Object && node.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
        && value.GetString() is { Length: > 0 } text
            ? text
            : null;
}

/// <summary>Templates of the public pages (<c>Site:Templates:*</c>).</summary>
public sealed class TemplatesOptions
{
    /// <summary>False: every page keeps the built-in layout, whatever the SiteTemplates module says.</summary>
    public bool Enabled { get; set; } = true;
}
