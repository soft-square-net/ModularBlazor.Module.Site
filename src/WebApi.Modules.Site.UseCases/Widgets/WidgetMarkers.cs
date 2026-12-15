using System.Text.RegularExpressions;

namespace soft.square.net.WebApi.Modules.Site.UseCases.Widgets;

/// <summary>
/// The <c>widget-area</c> blocks of a designed post (the contract with Module.ContentDesigner): an empty
/// <c>&lt;div class="mud-widget-area" data-widget-area="post.sidebar|post.after-body"&gt;&lt;/div&gt;</c>. Site fills each with
/// the area's widgets from the page's one Widgets answer (an <c>aside</c>, a <c>section</c> for <c>post.after-body</c>), and
/// takes it out when the area has none, so nothing is left behind. A second marker for the same area is taken out (the first wins).
/// </summary>
public static partial class WidgetMarkers
{
    /// <summary>True when the page holds a marker (of any area).</summary>
    public static bool Has(string html) => html.Contains("mud-widget-area", StringComparison.Ordinal) && Marker().IsMatch(html);

    /// <summary>True when the page holds a marker of <paramref name="area"/>.</summary>
    public static bool Has(string html, string area) =>
        Has(html) && Marker().Matches(html).Any(m => string.Equals(m.Groups["area"].Value, area, StringComparison.Ordinal));

    /// <summary>
    /// The page with each marker filled from <paramref name="widgets"/> (null: none) or, with no widgets for its area, taken out.
    /// A page without markers is returned as it was. On an AMP page the sidebar is never shown.
    /// </summary>
    public static string Apply(string html, WidgetsPage? widgets, bool amp)
    {
        if (!Has(html)) return html;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        return Marker().Replace(html, m =>
        {
            var area = m.Groups["area"].Value;
            if (!seen.Add(area)) return "";
            if (area is not (WidgetAreas.PostSidebar or WidgetAreas.PostAfterBody)) return "";
            if (amp && area == WidgetAreas.PostSidebar) return "";
            if (widgets?.Html(area) is not { } inner) return "";
            var tag = area == WidgetAreas.PostSidebar ? "aside" : "section";
            return $"<{tag} class=\"mud-widget-area\" data-widget-area=\"{area}\">{inner}</{tag}>";
        });
    }

    // The block renders exactly this; attribute order and spacing are tolerated, children are not (the element is empty).
    [GeneratedRegex(
        """<div\s+(?:class\s*=\s*"mud-widget-area"\s+data-widget-area\s*=\s*"(?<area>[^"]*)"|data-widget-area\s*=\s*"(?<area>[^"]*)"\s+class\s*=\s*"mud-widget-area")\s*>\s*</div>""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]
    private static partial Regex Marker();
}
