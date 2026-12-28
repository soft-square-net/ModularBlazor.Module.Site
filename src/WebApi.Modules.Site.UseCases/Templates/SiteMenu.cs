using System.Text.Json;

namespace soft.square.net.WebApi.Modules.Site.UseCases.Templates;

/// <summary>A section of the main menu and the sub-sections of its dropdown.</summary>
public sealed record SiteMenuEntry(string Term, string Title, IReadOnlyList<SiteMenuEntry> Entries);

/// <summary>The main menu an editor made in the SiteTemplates module, in one language. No entries: the site has no menu.</summary>
public sealed record SiteMenu(IReadOnlyList<SiteMenuEntry> Entries)
{
    /// <summary>No menu was made: the site shows the sections of its home page.</summary>
    public static readonly SiteMenu None = new([]);

    public const int MaxEntries = 12;
    public const int MaxSubEntries = 20;

    /// <summary>
    /// The menu from the module's JSON <c>{ version, entries: [ { term, title, entries: [ { term, title } ] } ] }</c>. What
    /// has no term or title is left out and numbers are bounded, whatever the module sent. Throws <see cref="JsonException"/>
    /// when it is not a JSON object.
    /// </summary>
    public static SiteMenu Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object) throw new JsonException("The menu answer is not a JSON object.");
        return new SiteMenu(Read(document.RootElement, MaxEntries, deeper: true));
    }

    private static List<SiteMenuEntry> Read(JsonElement node, int max, bool deeper)
    {
        var entries = new List<SiteMenuEntry>();
        if (!node.TryGetProperty("entries", out var items) || items.ValueKind != JsonValueKind.Array) return entries;
        foreach (var item in items.EnumerateArray())
        {
            if (entries.Count == max) break;
            // "." and ".." would change the address linked to.
            if (item.ValueKind != JsonValueKind.Object || Text(item, "term") is not { } term || term is "." or ".." || Text(item, "title") is not { } title) continue;
            entries.Add(new SiteMenuEntry(term, title, deeper ? Read(item, MaxSubEntries, deeper: false) : []));
        }
        return entries;
    }

    private static string? Text(JsonElement node, string name) =>
        node.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { } text && !string.IsNullOrWhiteSpace(text)
            ? text : null;
}
