using System.Net;
using System.Text.RegularExpressions;
using soft.square.net.WebApi.Modules.Site.UseCases.Ads;

namespace soft.square.net.WebApi.Modules.Site.UseCases.Pages;

/// <summary>
/// Display ads on a post's page (not its AMP page), after the site's other additions. In the head: the Ads Server's config
/// as an inert JSON block (<c>#mud-ads-config</c>), Google's consent tag when the config names it, and MudTail's ads plugin
/// (site edition) as a module script, which loads GPT and fills the slots. In the body, empty placeholders
/// (<c>&lt;div class="mud-ad" data-mud="ad-slot" data-ad-id="…"&gt;</c>):
/// <list type="bullet">
/// <item><c>top-banner</c>: after the article's <c>&lt;h1&gt;</c> on the site's own page; on a designed page, after the
/// breadcrumbs at the start of the body;</item>
/// <item><c>in-article</c>: after the <c>after</c>-th paragraph (<c>&lt;p&gt;…&lt;/p&gt;</c>) of the page's first
/// <c>&lt;article&gt;</c> (the site's own date line and summary not counted), never after its last one (and never before
/// its first); as many as the config has;</item>
/// <item><c>mobile-anchor</c>: before <c>&lt;/body&gt;</c>.</item>
/// </list>
/// Slot types Site does not know are left to later phases.
/// </summary>
public static partial class AdsInjection
{
    /// <summary>Where the plugin loads ads and the consent tool from (the site edition of MudTail's ads plugin).</summary>
    private const string Google =
        "https://securepubads.g.doubleclick.net https://fundingchoicesmessages.google.com https://*.doubleclick.net"
        + " https://*.googlesyndication.com https://adservice.google.com";

    /// <summary>
    /// The site's own page's policy while it shows ads: its own scripts (the plugin, the format chooser), GPT and Google's
    /// consent tool, ad frames, creatives' images and media over https; the chooser's beacon when it has one.
    /// </summary>
    public static string Csp(Uri? beacon) =>
        "default-src 'none'; script-src 'self' " + Google
        + "; connect-src 'self' " + Google + (beacon is null ? "" : " " + beacon.GetLeftPart(UriPartial.Authority))
        + "; frame-src https://tpc.googlesyndication.com https://*.googlesyndication.com https://*.doubleclick.net https://fundingchoicesmessages.google.com"
        + "; style-src 'self' 'unsafe-inline'; img-src 'self' https: data:; media-src 'self' https:; font-src 'self' data:"
        + "; base-uri 'none'; form-action 'none'; frame-ancestors 'self'";

    /// <summary>A slot's placeholder; the id is one the config parser allowed (letters, digits, <c>-</c>, <c>_</c>).</summary>
    public static string Slot(string id) =>
        "<div class=\"mud-ad\" data-mud=\"ad-slot\" data-ad-id=\"" + WebUtility.HtmlEncode(id) + "\"></div>";

    /// <param name="designed">A designed page (ContentDesigner's), not the site's own template.</param>
    /// <param name="pluginUrl">The plugin's address on the site (<see cref="AdsOptions.PluginUrl"/>); another value is ignored.</param>
    public static string Apply(string html, AdsPage ads, bool designed, string? pluginUrl)
    {
        if (!ads.Enabled || ads.Slots.Count == 0) return html;
        // In-article first: the paragraphs are counted before any other slot is placed.
        html = InArticle(html, ads.Slots.Where(s => s.Type == AdsSlot.InArticle && s.After is >= 1).ToList());
        if (ads.Slots.FirstOrDefault(s => s.Type == AdsSlot.TopBanner) is { } top)
            html = designed ? AfterCrumbs(html, Slot(top.Id)) : AfterHeading(html, Slot(top.Id));
        if (ads.Slots.FirstOrDefault(s => s.Type == AdsSlot.MobileAnchor) is { } anchor)
            html = BeforeBodyEnd(html, Slot(anchor.Id));
        return PageInjection.InHead(html, Head(ads, pluginUrl));
    }

    private static string Head(AdsPage ads, string? pluginUrl)
    {
        var plugin = IsSitePath(pluginUrl) ? pluginUrl! : AdsOptions.DefaultPluginUrl;
        return "<link rel=\"preconnect\" href=\"https://securepubads.g.doubleclick.net\">"
               + "<script type=\"application/json\" id=\"mud-ads-config\">" + ads.Config + "</script>"
               + (ads.CmpPublisherId is { } pub
                   ? "<script async src=\"https://fundingchoicesmessages.google.com/i/" + pub + "?ers=1\"></script>"
                   : "")
               + "<script type=\"module\" src=\"" + WebUtility.HtmlEncode(plugin) + "\"></script>";
    }

    /// <summary>A path on the site's own host (<c>/…</c>, not <c>//host</c>): what the CSP's <c>'self'</c> allows.</summary>
    private static bool IsSitePath(string? url) =>
        url is { Length: > 1 } && url[0] == '/' && url[1] != '/' && url[1] != '\\' && !url.Any(char.IsControl) && !url.Contains('"');

    /// <summary>The in-article slots, each after its paragraph of the page's (first) article while one follows it.</summary>
    private static string InArticle(string html, IReadOnlyList<AdsSlot> slots)
    {
        if (slots.Count == 0 || ArticleStart().Match(html) is not { Success: true } start) return html;
        var from = start.Index + start.Length;
        var end = html.IndexOf("</article>", from, StringComparison.OrdinalIgnoreCase);
        if (end < 0) return html;
        // The article's paragraphs, but the site's own page's date line and summary.
        var ends = Paragraph().Matches(html[from..end]).Where(p => !OwnParagraph().IsMatch(p.Groups[1].Value))
            .Select(p => from + p.Index + p.Length).ToList();
        // Never after the last paragraph; one slot per paragraph; from the end, so the earlier positions hold.
        var placed = slots.Where(s => s.After < ends.Count).GroupBy(s => s.After!.Value).Select(g => g.First())
            .OrderByDescending(s => s.After).ToList();
        foreach (var slot in placed) html = html.Insert(ends[slot.After!.Value - 1], Slot(slot.Id));
        return html;
    }

    /// <summary>After the article's <c>&lt;/h1&gt;</c> (the page's first without an article); at the body's start when it has none.</summary>
    private static string AfterHeading(string html, string block)
    {
        var article = ArticleStart().Match(html);
        var h1 = html.IndexOf("</h1>", article.Success ? article.Index : 0, StringComparison.OrdinalIgnoreCase);
        return h1 < 0 ? PageInjection.AtBodyStart(html, block) : html.Insert(h1 + 5, block);
    }

    /// <summary>After the site's breadcrumbs (at the start of the body), else at the body's start.</summary>
    private static string AfterCrumbs(string html, string block)
    {
        var crumbs = html.IndexOf("<nav class=\"site-crumbs\"", StringComparison.Ordinal);
        var end = crumbs < 0 ? -1 : html.IndexOf("</nav>", crumbs, StringComparison.Ordinal);
        return end < 0 ? PageInjection.AtBodyStart(html, block) : html.Insert(end + 6, block);
    }

    private static string BeforeBodyEnd(string html, string block)
    {
        var end = html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
        return end < 0 ? html : html.Insert(end, block);
    }

    [GeneratedRegex(@"<p\b([^>]*)>.*?</p>", RegexOptions.IgnoreCase | RegexOptions.Singleline, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Paragraph();

    /// <summary>The default template's date line and summary (<c>class="meta"</c>, <c>class="summary"</c>).</summary>
    [GeneratedRegex(@"^\s+class=""(meta|summary)""$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex OwnParagraph();

    [GeneratedRegex(@"<article\b[^>]*>", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000)]
    private static partial Regex ArticleStart();
}
