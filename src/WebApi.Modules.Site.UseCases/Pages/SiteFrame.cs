using System.Net;
using System.Text;
using soft.square.net.WebApi.Modules.Site.UseCases.Brand;

namespace soft.square.net.WebApi.Modules.Site.UseCases.Pages;

/// <summary>
/// What every page of the site has around its content: the header (the site's name, the page's other languages), the footer,
/// and the theme (one set of colors, light and dark). A page the site writes and a page a design or a module drew get the
/// same. Colors are MudTail's palette, with the site's plain ones where its stylesheets are not loaded. Not for AMP pages.
/// </summary>
/// <param name="Name">The site's name.</param>
/// <param name="HomeHref">The home page in the page's language.</param>
/// <param name="Alternates">The page in its languages; fewer than two: no switcher.</param>
/// <param name="Sections">The sections the home page shows, as the menu of every page; null or empty: no menu.</param>
/// <param name="Current">The page's own path: its menu entry is marked.</param>
/// <param name="FeedHref">The site's RSS feed; null: none.</param>
/// <param name="Brand">The tenant's brand, whose logo stands before the name; null: the name alone.</param>
public sealed record SiteFrame(string Name, string HomeHref, string Culture, IReadOnlyList<Alternate>? Alternates = null, string? FeedHref = null,
    IReadOnlyList<Crumb>? Sections = null, string? Current = null, SiteBrand? Brand = null)
{
    /// <summary>
    /// The site's colors, light and dark, and links that stay readable: on a colored tone or background they take its text
    /// color. The links' rules are all <c>:where()</c>, so whatever a page says of its own links wins.
    /// </summary>
    public const string ThemeCss =
        ":root{--site-ink:#15191e;--site-muted:#4a525c;--site-line:#cdd2d9;--site-band:#f3f4f6;--site-brand:#b00f1c;--site-dark:#14181d;--site-on-dark:#fff;" +
        "--site-sans:'IBM Plex Sans Arabic',system-ui,-apple-system,'Segoe UI',Tahoma,Arial,sans-serif;" +
        "--site-display:'Noto Kufi Arabic','IBM Plex Sans Arabic',system-ui,-apple-system,'Segoe UI',Tahoma,Arial,sans-serif}" +
        ":where([data-mb-tone=accent],[data-mb-tone=inverse],[data-mb-bg]:not([data-mb-bg=surface])) :where(a){color:inherit}" +
        "@media (prefers-color-scheme:dark){:root{--site-ink:#eef1f4;--site-muted:#b6bec8;--site-line:#333b45;--site-band:#1a1f25;--site-brand:#ff8a70;" +
        "--site-dark:#1a1f25;--mud-palette-background:#0f1215;--mud-palette-surface:#1a1f25;--mud-palette-text-primary:#eef1f4;" +
        "--mud-palette-text-secondary:#b6bec8;--mud-palette-lines-default:#333b45;--mud-palette-primary:#8ec5ff;--mud-palette-primary-contrast:#0f1215}" +
        ":where(body){background:#0f1215;color:#eef1f4}" +
        ":where(a:not([data-mb-tone=accent] a,[data-mb-tone=inverse] a,[data-mb-bg]:not([data-mb-bg=surface]) a)){color:#8ec5ff}}";

    public const string Css =
        ".site-head,.site-foot{font-family:var(--site-sans);line-height:1.5}.site-head{border-block-end:1px solid var(--site-line);margin-block-end:.5rem}" +
        ".site-in{box-sizing:border-box;max-width:75rem;margin-inline:auto;padding-inline:1rem;display:flex;flex-wrap:wrap;align-items:center;justify-content:space-between;gap:.5rem 1.5rem}" +
        ".site-head>.site-in:first-child{min-height:4rem}" +
        ":is(.site-head,.site-foot) a{color:inherit;text-decoration:none}:is(.site-head,.site-foot) a:hover{text-decoration:underline}" +
        ".site-name{font-family:var(--site-display);font-weight:700;font-size:1.625rem;line-height:1.4}" +
        ":is(.site-head,.site-foot) ul{list-style:none;margin:0;padding:0;display:flex;flex-wrap:wrap;gap:.5rem 1.25rem;font-size:.9375rem}" +
        ".site-menu{border-block-start:1px solid var(--site-line)}.site-menu ul{flex-wrap:nowrap;overflow-x:auto;gap:1.5rem}" +
        ".site-menu a{display:block;padding-block:.75rem;font-weight:600;white-space:nowrap;border-block-end:3px solid transparent}" +
        ".site-menu a[aria-current]{border-color:var(--site-brand)}.site-menu a:hover{text-decoration:none;color:var(--site-brand)}" +
        ".site-foot{margin-block-start:3rem;padding-block:2rem;background:var(--site-dark);color:var(--site-on-dark)}";

    /// <summary>The header: the site's name, and the page in its other languages.</summary>
    public string Header()
    {
        var text = SiteText.For(Culture);
        var html = new StringBuilder("<header class=\"site-head\"><div class=\"site-in\"><a class=\"site-name\" href=\"").Append(Encode(HomeHref)).Append("\">")
            .Append(Logo(Brand?.Logo)).Append(Encode(Name)).Append("</a>");
        var languages = (Alternates ?? []).Where(a => a.Language != Alternate.Default).ToList();
        if (languages.Count > 1)
        {
            html.Append("<nav class=\"site-langs\" aria-label=\"").Append(Encode(text.Languages)).Append("\"><ul>");
            foreach (var language in languages)
            {
                html.Append("<li>");
                if (string.Equals(language.Language, Culture, StringComparison.OrdinalIgnoreCase))
                    html.Append("<span aria-current=\"true\" lang=\"").Append(Encode(language.Language)).Append("\">")
                        .Append(Encode(SiteText.NameOf(language.Language))).Append("</span>");
                else
                    html.Append("<a href=\"").Append(Encode(language.Href)).Append("\" hreflang=\"").Append(Encode(language.Language))
                        .Append("\" lang=\"").Append(Encode(language.Language)).Append("\">").Append(Encode(SiteText.NameOf(language.Language))).Append("</a>");
                html.Append("</li>");
            }
            html.Append("</ul></nav>");
        }
        html.Append("</div>");
        if (Sections is { Count: > 0 })
        {
            html.Append("<nav class=\"site-menu\" aria-label=\"").Append(Encode(text.Sections)).Append("\"><div class=\"site-in\"><ul>");
            foreach (var entry in Menu(text))
                html.Append("<li><a href=\"").Append(Encode(entry.Url!)).Append(entry.Url == Current ? "\" aria-current=\"page\">" : "\">")
                    .Append(Encode(entry.Name)).Append("</a></li>");
            html.Append("</ul></div></nav>");
        }
        return html.Append("</header>").ToString();
    }

    /// <summary>The footer: the site's name, its home page and its feed.</summary>
    public string Footer()
    {
        var text = SiteText.For(Culture);
        var html = new StringBuilder("<footer class=\"site-foot\"><div class=\"site-in\"><span class=\"site-name\">").Append(Logo(Brand?.DarkLogo ?? Brand?.Logo)).Append(Encode(Name))
            .Append("</span><nav aria-label=\"").Append(Encode(text.SiteLinks)).Append("\"><ul>");
        foreach (var entry in Menu(text))
            html.Append("<li><a href=\"").Append(Encode(entry.Url!)).Append("\">").Append(Encode(entry.Name)).Append("</a></li>");
        if (FeedHref is { } feed)
            html.Append("<li><a href=\"").Append(Encode(feed)).Append("\">RSS</a></li>");
        return html.Append("</ul></nav></div></footer>").ToString();
    }

    /// <summary>The logo; the name follows it, so it says nothing to a screen reader.</summary>
    private static string Logo(string? href) => href is null ? "" : "<img class=\"site-logo\" src=\"" + Encode(href) + "\" alt=\"\">";

    private IEnumerable<Crumb> Menu(SiteText text) => [new(text.Home, HomeHref), .. Sections ?? []];

    /// <summary>
    /// The style a page written elsewhere gets, last in its head. The class tells the formats' script to keep it when it
    /// changes the page's styles.
    /// </summary>
    public const string Style = "<style class=\"site-frame\">" + ThemeCss + Css + "</style>";

    /// <summary>The whole page written elsewhere, in the frame.</summary>
    public string Around(string html) =>
        PageInjection.AtBodyEnd(PageInjection.AtBodyStart(PageInjection.InHead(html, Style), Header()), Footer());

    private static string Encode(string value) => WebUtility.HtmlEncode(value);
}
