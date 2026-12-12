using System.Net;
using System.Security.Cryptography;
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
/// <c>&lt;article&gt;</c> (the page's own summary, byline and date lines not counted), never after its last one (and never before
/// its first); as many as the config has;</item>
/// <item><c>mobile-anchor</c>: before <c>&lt;/body&gt;</c>.</item>
/// </list>
/// Slot types Site does not know are left to later phases.
/// </summary>
public static partial class AdsInjection
{
    /// <summary>
    /// The site's own page's policy while it shows ads: the strict, nonce-based policy Google's Publisher Tag supports
    /// (developers.google.com/publisher-tag/guides/content-security-policy). Scripts run when they carry the page's nonce
    /// (Site's own, the consent tag, the plugin) or when one of those loads them ('strict-dynamic': GPT and what it loads);
    /// 'unsafe-inline' and https: only for browsers without 'strict-dynamic', which ignore both otherwise. Connections,
    /// frames, images and media go to any https host: Google's ad hosts change over time, so a list would break ads.
    /// Creatives render in cross-domain SafeFrames (the plugin forces them), so the page's policy never reaches them.
    /// </summary>
    /// <param name="beacon">The format chooser's beacon, when it has one (kept even when it is not https).</param>
    /// <param name="nonce">The response's nonce (<see cref="NewNonce"/>), on every script of the page (<see cref="Apply"/>).</param>
    /// <param name="pbsOrigin">Our Prebid Server's origin from the page config; listed in <c>connect-src</c> because it need not be https
    /// (a local one is not).</param>
    public static string Csp(Uri? beacon, string nonce, string? pbsOrigin = null) =>
        "default-src 'self'; script-src 'nonce-" + nonce + "' 'strict-dynamic' 'unsafe-inline' 'unsafe-eval' https:"
        + "; connect-src 'self' https:" + (beacon is null ? "" : " " + beacon.GetLeftPart(UriPartial.Authority))
        + (pbsOrigin is null ? "" : " " + pbsOrigin)
        + "; frame-src https:; img-src 'self' https: data:; media-src 'self' https:; style-src 'self' 'unsafe-inline'"
        + "; font-src 'self' data:; object-src 'none'; base-uri 'none'; form-action 'none'; frame-ancestors 'self'";

    /// <summary>A fresh nonce for one response: 128 random bits, base64.</summary>
    public static string NewNonce() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));

    /// <summary>A slot's placeholder; the id is one the config parser allowed (letters, digits, <c>-</c>, <c>_</c>).</summary>
    public static string Slot(string id) =>
        "<div class=\"mud-ad\" data-mud=\"ad-slot\" data-ad-id=\"" + WebUtility.HtmlEncode(id) + "\"></div>";

    /// <summary>
    /// A slot's placeholder. A slot the design placed (<see cref="AdsSlot.Placed"/>) also keeps its room in the first paint: the
    /// heights as variables (<c>--mud-ad-reserve-m</c> on phones, <c>-d</c> from 768 px up; <see cref="ReserveCss"/> reads them) and the design's
    /// own <c>data-mb-*</c> attributes (<paramref name="extra"/>: hidden, span, order …). A rule's slot is exactly <see cref="Slot(string)"/>.
    /// </summary>
    public static string Slot(AdsSlot slot, string extra = "")
    {
        if (!slot.Placed) return Slot(slot.Id);
        var room = slot.Type != AdsSlot.MobileAnchor && slot.Reserve is { } r
            ? " style=\"--mud-ad-reserve-m:" + r.Mobile + "px;--mud-ad-reserve-d:" + r.Desktop + "px\" data-ad-reserve=\""
              + (r.Mobile > 0 ? "m" : "") + (r.Desktop > 0 ? "d" : "") + "\""
            : "";
        return "<div class=\"mud-ad\" data-mud=\"ad-slot\" data-ad-id=\"" + WebUtility.HtmlEncode(slot.Id) + "\"" + room + extra + "></div>";
    }

    /// <summary>
    /// The first paint's room for placed slots, in the head (the plugin's own styles arrive with its script): the same rules as
    /// MudTail's slot styles. A slot with no height on a device class (<c>data-ad-reserve</c> without that letter) takes no room there.
    /// </summary>
    public const string ReserveCss =
        ".mud-ad[data-ad-reserve]{--mud-ad-reserve:var(--mud-ad-reserve-m,0px);min-block-size:calc(var(--mud-ad-reserve) + var(--mud-ad-label-size,1.25rem))}"
        + "@media(min-width:768px){.mud-ad[data-ad-reserve]{--mud-ad-reserve:var(--mud-ad-reserve-d,0px)}"
        + ".mud-ad[data-ad-reserve=\"m\"]{display:none}}"
        + "@media(max-width:767.98px){.mud-ad[data-ad-reserve=\"d\"]{display:none}}";

    /// <param name="designed">A designed page (ContentDesigner's), not the site's own template.</param>
    /// <param name="pluginUrl">The plugin's address on the site (<see cref="AdsOptions.PluginUrl"/>); another value is ignored.</param>
    /// <param name="nonce">The response's nonce, written on every script of the page; null for a page without a policy.</param>
    public static string Apply(string html, AdsPage ads, bool designed, string? pluginUrl, string? nonce = null)
    {
        if (!ads.Enabled || ads.Slots.Count == 0) return AdsMarkers.Strip(html);
        // The design wins per kind: a kind the design placed (and the Ads Server accepted) is not added from the rules too. The
        // Ads Server already leaves those out; an older one that does not know "placed" has none placed, so the rules stand.
        var designedKinds = ads.Slots.Where(s => s.Placed).Select(s => s.Type).ToHashSet(StringComparer.Ordinal);
        var rules = ads.Slots.Where(s => !s.Placed && !designedKinds.Contains(s.Type)).ToList();
        // The design's markers become placeholders where they stand; the others (rejected, unknown) are gone.
        html = AdsMarkers.Resolve(html, ads.Slots);
        // In-article first: the paragraphs are counted before any other slot is placed.
        html = InArticle(html, ads.Slots.Where(s => s.Type == AdsSlot.InArticle && s.After is >= 1 && (s.Placed || rules.Contains(s))).ToList());
        if (rules.FirstOrDefault(s => s.Type == AdsSlot.TopBanner) is { } top)
            html = designed ? AfterCrumbs(html, Slot(top.Id)) : AfterHeading(html, Slot(top.Id));
        if (rules.FirstOrDefault(s => s.Type == AdsSlot.MobileAnchor) is { } anchor)
            html = BeforeBodyEnd(html, Slot(anchor.Id));
        html = PageInjection.InHead(html, Head(ads, pluginUrl));
        return nonce is null ? html : ScriptTag().Replace(html, "<script nonce=\"" + nonce + "\"");
    }

    private static string Head(AdsPage ads, string? pluginUrl)
    {
        var plugin = IsSitePath(pluginUrl) ? pluginUrl! : AdsOptions.DefaultPluginUrl;
        return "<link rel=\"preconnect\" href=\"https://securepubads.g.doubleclick.net\">"
               + (ads.Slots.Any(s => s.Placed && s.Type != AdsSlot.MobileAnchor && s.Reserve is not null) ? "<style>" + ReserveCss + "</style>" : "")
               + "<script type=\"application/json\" id=\"mud-ads-config\">" + ads.Config + "</script>"
               + (ads.CmpPublisherId is { } pub
                   ? "<script async src=\"https://fundingchoicesmessages.google.com/i/" + pub + "?ers=1\"></script>"
                   : "")
               + "<script type=\"module\" src=\"" + WebUtility.HtmlEncode(plugin) + "\"></script>";
    }

    /// <summary>A script tag's start (not one that already has its nonce).</summary>
    [GeneratedRegex(@"<script(?=[\s>])(?![^>]*\snonce=)", RegexOptions.IgnoreCase)]
    private static partial Regex ScriptTag();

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
        foreach (var slot in placed) html = html.Insert(ends[slot.After!.Value - 1], Slot(slot));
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

    /// <summary>
    /// The page's own lines, not the story's paragraphs: the default template's date line and summary (<c>class="meta"</c>,
    /// <c>class="summary"</c>) and a designed page's property lines (summary, byline, date: <c>data-mb-prop="…"</c>).
    /// </summary>
    [GeneratedRegex(@"^\s+(class=""(meta|summary)""|data-mb-prop=""[^""]*"")$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex OwnParagraph();

    [GeneratedRegex(@"<article\b[^>]*>", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000)]
    private static partial Regex ArticleStart();
}
