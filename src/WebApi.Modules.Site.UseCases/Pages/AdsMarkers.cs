using System.Text.RegularExpressions;
using soft.square.net.WebApi.Modules.Site.UseCases.Ads;

namespace soft.square.net.WebApi.Modules.Site.UseCases.Pages;

/// <summary>
/// The ad markers of a designed page (ContentDesigner's <c>ad-slot</c> block): an empty
/// <c>&lt;div class="cd-ad" data-ad-slot="{code}" data-ad-kind="{kind}" data-ad-place="{place}" [data-ad-after="{n}"] …&gt;&lt;/div&gt;</c>.
/// Attributes are matched, never the whole tag: the design's own per-view attributes (<c>data-mb-hidden</c>, <c>data-mb-span</c>, …)
/// follow the contract ones, and the placeholder keeps them. A page without a marker has none of this: its HTML is not touched.
/// </summary>
public static partial class AdsMarkers
{
    /// <summary>The Ads Server takes at most this many <c>placed</c> values; markers beyond them are removed.</summary>
    public const int MaxPlaced = 12;

    /// <summary>One marker as the page has it.</summary>
    /// <param name="Extra">The design's own <c>data-mb-*</c> attributes, as written (each starts with a space), for the placeholder.</param>
    public sealed record Marker(string Code, string Place, int? After, string Extra);

    public static bool Has(string html) => html.Contains("data-ad-slot=", StringComparison.Ordinal) && Tag().IsMatch(html);

    /// <summary>
    /// The <c>placed=</c> values for the page's markers, in document order: the first marker of a <c>place</c> only, those with a
    /// well formed code and place only, at most <see cref="MaxPlaced"/>. <c>after</c> counts only for the kind <c>in-article</c>.
    /// </summary>
    public static IReadOnlyList<string> Placed(string html) => [.. Distinct(html).Select(m =>
        m.Code + "@" + m.Place + (m.After is { } n ? "~" + n : ""))];

    /// <summary>Every marker, with the page's first of each place only (a later one with the same place is a duplicate).</summary>
    public static IReadOnlyList<Marker> Distinct(string html)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var list = new List<Marker>();
        foreach (Match tag in Tag().Matches(html))
            if (Read(tag) is { } m && seen.Add(m.Place) && list.Count < MaxPlaced) list.Add(m);
        return list;
    }

    /// <summary>The page without any marker: the page has no ads (or none the Ads Server accepted).</summary>
    public static string Strip(string html) => Tag().Replace(html, "");

    /// <summary>
    /// Each marker the config lists as placed becomes its placeholder in place; every other marker is removed. In-article slots
    /// with <c>after</c> are not written here: they are the slots for <see cref="AdsInjection"/>'s paragraph rules (their marker is removed).
    /// </summary>
    public static string Resolve(string html, IReadOnlyList<AdsSlot> slots)
    {
        var placed = slots.Where(s => s.Placed).GroupBy(s => s.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var written = new HashSet<string>(StringComparer.Ordinal);
        return Tag().Replace(html, tag =>
        {
            if (Read(tag) is not { } m || !placed.TryGetValue(m.Place, out var slot)) return "";
            // Moved by its paragraph, or a second marker of the same place: not here.
            if (slot is { Type: AdsSlot.InArticle, After: >= 1 } || !written.Add(m.Place)) return "";
            return AdsInjection.Slot(slot, m.Extra);
        });
    }

    private static Marker? Read(Match tag)
    {
        var attrs = tag.Groups["attrs"].Value;
        if (Attribute("data-ad-slot", attrs) is not { } code || !Part().IsMatch(code)) return null;
        if (Attribute("data-ad-place", attrs) is not { } place || !Part().IsMatch(place)) return null;
        int? after = null;
        if (Attribute("data-ad-kind", attrs) == AdsSlot.InArticle && Attribute("data-ad-after", attrs) is { } a
            && int.TryParse(a, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) && n is >= 1 and <= 50)
            after = n;
        var extra = string.Concat(DesignAttribute().Matches(attrs).Select(x => " " + x.Value));
        return new Marker(code, place, after, extra);
    }

    private static string? Attribute(string name, string attrs) =>
        Regex.Match(attrs, @"(?<=\s)" + Regex.Escape(name) + @"=""([^""]*)""", RegexOptions.None, TimeSpan.FromSeconds(1)) is { Success: true } m
            ? m.Groups[1].Value : null;

    /// <summary>An empty <c>div</c> that has a <c>data-ad-slot</c> attribute (no other markup inside).</summary>
    [GeneratedRegex(@"<div(?<attrs>(?:\s[^>]*?)?\sdata-ad-slot=""[^""]*""[^>]*)>\s*</div>", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Tag();

    [GeneratedRegex("^[A-Za-z0-9_-]{1,40}$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Part();

    /// <summary>The design's per-view attributes, <c>data-mb-…="value"</c> (hidden, span, order …): letters, digits, <c>-</c> and a safe value.</summary>
    [GeneratedRegex(@"(?<=\s)data-mb-(?!template=)[a-z0-9-]+=""[A-Za-z0-9_ .:,%/-]*""", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex DesignAttribute();
}
