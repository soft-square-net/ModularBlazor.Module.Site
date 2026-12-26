using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;
using soft.square.net.WebApi.Modules.Site.UseCases.Templates;
using soft.square.net.WebApi.Modules.Site.UseCases.Widgets;

namespace soft.square.net.WebApi.Modules.Site.UseCases.Pages;

/// <summary>
/// The plain page of a published post that has no published design, as a responsive page or an AMP page, and the site's
/// error pages. Every value of the post is HTML-encoded; formatted text goes through <see cref="RichTextSanitizer"/>.
/// <para>The published document comes without its field definitions (an anonymous reader cannot read them), so the page
/// shows what is surely text: the title, the summary, the body values of the standard fields, the text of the post's
/// blocks and any other value that holds markup. The authors are those Content
/// names beside the document. Other values (names, dates, ids, choices, files) are left out, and so
/// are images and media, whose public addresses and sizes the document does not hold.</para>
/// </summary>
public sealed partial class DefaultTemplate(RichTextSanitizer sanitizer)
{
    private const int MaxDepth = 12;

    /// <summary>What the page may load: its own inline style, nothing else.</summary>
    public const string PageCsp = "default-src 'none'; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'; frame-ancestors 'self'";

    /// <summary>The AMP page also loads the AMP runtime.</summary>
    public const string AmpCsp = "default-src 'none'; script-src https://cdn.ampproject.org; connect-src https://cdn.ampproject.org; style-src 'unsafe-inline'; img-src data:; base-uri 'none'; form-action 'none'";

    private static readonly HashSet<string> BodyKeys = new(StringComparer.Ordinal)
        { "body", "articleBody", "text", "reviewBody", "recipeInstructions", "transcript", "backstory" };

    private const string Css =
        "body{margin:0;font:1.125rem/1.7 system-ui,-apple-system,'Segoe UI',Tahoma,Arial,sans-serif;color:#1b1b1b;background:#fff}" +
        "main{max-width:42rem;margin-inline:auto;padding:1.5rem 1rem}" +
        "h1{font-size:1.9rem;line-height:1.3;margin-block:0 .5rem}h2{font-size:1.35rem;line-height:1.4}" +
        ".meta{color:#555;font-size:.95rem}.summary{font-size:1.25rem;color:#333}" +
        "blockquote{margin-inline:0;padding-inline-start:1rem;border-inline-start:4px solid #bbb}" +
        "pre{overflow:auto}table{display:block;overflow:auto;border-collapse:collapse}th,td{border:1px solid #ccc;padding:.3rem .6rem;text-align:start}" +
        "p,li,h1,h2,blockquote{overflow-wrap:break-word}" +
        "@media (prefers-color-scheme:dark){body{color:#eee;background:#121212}.meta{color:#aaa}.summary{color:#ccc}a{color:#8ab4f8}}";

    private const string AmpBoilerplate =
        "<style amp-boilerplate>body{-webkit-animation:-amp-start 8s steps(1,end) 0s 1 normal both;-moz-animation:-amp-start 8s steps(1,end) 0s 1 normal both;-ms-animation:-amp-start 8s steps(1,end) 0s 1 normal both;animation:-amp-start 8s steps(1,end) 0s 1 normal both}@-webkit-keyframes -amp-start{from{visibility:hidden}to{visibility:visible}}@-moz-keyframes -amp-start{from{visibility:hidden}to{visibility:visible}}@-ms-keyframes -amp-start{from{visibility:hidden}to{visibility:visible}}@-o-keyframes -amp-start{from{visibility:hidden}to{visibility:visible}}@keyframes -amp-start{from{visibility:hidden}to{visibility:visible}}</style><noscript><style amp-boilerplate>body{-webkit-animation:none;-moz-animation:none;-ms-animation:none;animation:none}</style></noscript>";

    /// <summary>The post's headline in the page's language: a translation is in the document's values, the title stays in its own.</summary>
    public static string TitleOf(SitePost post)
    {
        var root = Property(post.Document, "content");
        return Text(root, "headline") ?? Text(root, "title") ?? post.Title;
    }

    /// <param name="canonical">The canonical link, absolute or a site-root path, already encoded.</param>
    /// <param name="ampLink">The AMP page's link, encoded; left out on the AMP page itself and while the tenant's AMP is off.</param>
    /// <param name="alternates">The post in each of its languages (<c>hreflang</c>, then <c>x-default</c>), encoded; also the language switcher.</param>
    public string Post(SitePost post, string culture, bool amp, string canonical, string? ampLink,
        IReadOnlyList<Alternate>? alternates = null, WidgetsPage? widgets = null,
        IReadOnlyList<IReadOnlyList<LayoutCell>>? layout = null, IReadOnlyList<string>? stylesheets = null)
    {
        var root = Property(post.Document, "content");
        var summary = Text(post.Summary) ?? Text(root, "description");
        var title = TitleOf(post);
        var html = Head(culture, title, summary, amp);
        html.Append("<link rel=\"canonical\" href=\"").Append(Encode(canonical)).Append("\">");
        if (!amp && ampLink is not null) html.Append("<link rel=\"amphtml\" href=\"").Append(Encode(ampLink)).Append("\">");
        Alternates(html, alternates);
        // With a template the widgets are where it places them.
        var afterBody = layout is null ? widgets?.Html(WidgetAreas.PostAfterBody) : null;
        var sidebar = amp || layout is not null ? null : widgets?.Html(WidgetAreas.PostSidebar);
        if (layout is not null) Stylesheets(html, stylesheets ?? []);
        var start = html.Length;
        if (layout is null) Style(html, amp, sidebar is not null || afterBody is not null);
        // The sidebar is for the web page only; the AMP page keeps one column (it has no room for a second one).
        html.Append("</head><body>");
        if (sidebar is not null) html.Append("<div class=\"site-layout\">");
        html.Append(layout is null ? "<main>" : "<main class=\"site-listing site-template\">");
        Switcher(html, culture, alternates);
        var article = html.Length;
        html.Append("<article><h1>").Append(Encode(title)).Append("</h1>");
        var date = post.PublishedAt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        html.Append("<p class=\"meta\">").Append(Encode(SiteText.For(culture).Published))
            .Append(": <time datetime=\"").Append(post.PublishedAt.ToString("yyyy-MM-ddTHH:mm:ssK", CultureInfo.InvariantCulture))
            .Append("\" dir=\"ltr\">").Append(date).Append("</time></p>");
        Byline(html, post.Authors, culture);
        if (summary is not null) html.Append("<p class=\"summary\">").Append(Encode(summary)).Append("</p>");

        var hasBody = false;
        if (root.ValueKind == JsonValueKind.Object)
            foreach (var value in root.EnumerateObject())
            {
                if (value.Name is "headline" or "title" or "name" or "description" || Text(value.Value) is not { } text) continue;
                if (!BodyKeys.Contains(value.Name) && !IsMarkup(text)) continue;
                Formatted(html, text);
                hasBody |= value.Name == "body";
            }
        // Content serves the plain-text body beside the document when no value of the document holds it.
        if (!hasBody && Text(post.Body) is { } body) Formatted(html, body);

        Blocks(html, post.Document, 1);
        html.Append("</article>");
        if (layout is not null)
        {
            // The article just written is the main region; the style in the head depends on what the rows hold.
            var written = html.ToString(article, html.Length - article);
            html.Length = article;
            var rows = Rows(layout, SiteText.For(culture), widgets, cell => cell.Append(written), out var hasWidgets);
            html.Append(rows).Append("</main></body></html>");
            html.Insert(start, "<style>" + Css + ListCss + LayoutCss + ArticleCss + (hasWidgets ? WidgetCss : "") + "</style>");
            return html.ToString();
        }
        if (afterBody is not null) html.Append(afterBody);
        html.Append("</main>");
        if (sidebar is not null) Sidebar(html, culture, sidebar);
        html.Append("</body></html>");
        return html.ToString();
    }

    /// <summary>The authors, each linked to their page.</summary>
    private static void Byline(StringBuilder html, IReadOnlyList<SiteAuthor> authors, string culture)
    {
        if (authors.Count == 0) return;
        var text = SiteText.For(culture);
        html.Append("<p class=\"meta\">").Append(Encode(text.By)).Append(' ');
        for (var i = 0; i < authors.Count; i++)
        {
            if (i > 0) html.Append(text.Comma);
            var name = $"<bdi>{Encode(authors[i].Name)}</bdi>";
            html.Append(SitePages.AuthorPath(authors[i], culture) is { } path ? $"<a href=\"{Encode(path)}\" rel=\"author\">{name}</a>" : name);
        }
        html.Append("</p>");
    }

    /// <summary>The CSS of the site's list pages, besides the page's.</summary>
    private const string AuthorCss =
        ".site-photo{border-radius:50%;object-fit:cover}.site-links{list-style:none;padding:0;display:flex;flex-wrap:wrap;gap:1rem}";

    private const string ListCss =
        "main.site-listing{max-width:64rem}" +
        ".site-head{display:flex;flex-wrap:wrap;align-items:center;justify-content:space-between;gap:.5rem;max-width:64rem;margin-inline:auto;padding:.75rem 1rem 0}" +
        ".site-head .site-name{font-weight:700;font-size:1.25rem;text-decoration:none;color:inherit}" +
        ".site-langs ul{list-style:none;margin:0;padding:0;display:flex;gap:.75rem;font-size:.95rem}" +
        ".site-intro{color:#444;max-width:42rem}" +
        ".site-list{list-style:none;margin:1.5rem 0;padding:0;display:grid;gap:1.5rem;grid-template-columns:repeat(auto-fill,minmax(16rem,1fr))}" +
        // :where(): the site's look of a card gives way to the sizes and spacing its display sets (data-mb-*).
        ":where(.site-list) img{max-width:100%;height:auto;display:block}:where(.site-list) :is(h2,h3){font-size:1.15rem;line-height:1.4}" +
        ".site-list>li>article>:is(h2,h3){margin-block:.5rem .25rem}" +
        ":where(.site-list :is([data-df-chips],[data-df-tags])){list-style:none;margin:0;padding:0;display:flex;flex-wrap:wrap;gap:.25rem .5rem;justify-self:start}" +
        ":where(.site-list :is([data-df-chips],[data-df-tags])[data-mb-tone]:not([data-mb-tone=default])){padding-inline:.5rem}" +
        // A card is one link to its post: it reads as text, and only its title is underlined when pointed at or focused.
        ".site-list a[data-df-node=link]{display:block;color:inherit;text-decoration:none}" +
        ".site-list a[data-df-node=link]:is(:hover,:focus-visible) :is(h2,h3){text-decoration:underline}" +
        ".site-pager{display:flex;gap:1rem;align-items:center;justify-content:center;margin-block:2rem}" +
        // The stylesheets' theme is light unless told otherwise: its colors on the site's dark page.
        "@media (prefers-color-scheme:dark){.site-intro{color:#bbb}:root{--mud-palette-background:#121212;--mud-palette-surface:#1e1e1e;" +
        "--mud-palette-text-primary:#eee;--mud-palette-text-secondary:#bbb;--mud-palette-lines-default:#333;" +
        "--mud-palette-primary:#8ab4f8;--mud-palette-primary-contrast:#121212}}";

    /// <summary>
    /// The site's page of a list (home, section, tag): the site's name and language switcher, the heading and description,
    /// each post in its list display (as Content rendered it), the pager, and the head the page was given.
    /// </summary>
    public string List(ListPageModel page)
    {
        var html = Head(page.Culture, page.Title, page.Description, amp: false);
        if (page.NoIndex) html.Append(PageInjection.NoIndexMeta);
        html.Append("<link rel=\"canonical\" href=\"").Append(Encode(page.Canonical)).Append("\">");
        Alternates(html, page.Alternates);
        foreach (var feed in page.Feeds)
            html.Append("<link rel=\"alternate\" type=\"").Append(feed.Type).Append("\" title=\"").Append(Encode(feed.Title))
                .Append("\" href=\"").Append(Encode(feed.Href)).Append("\">");
        html.Append(page.JsonLd);
        Stylesheets(html, page.Stylesheets);
        if (page.Layout is { } layout) return Arranged(html, page, layout);
        html.Append("<style>").Append(Css).Append(ListCss).Append(page.Photo is null && page.Links is null ? "" : AuthorCss).Append(page.Widgets?.Html(page.SidebarArea) is not null || page.Widgets?.Html(WidgetAreas.HomeAfterList) is not null ? WidgetCss : "").Append("</style></head><body>");
        var text = SiteText.For(page.Culture);
        Header(html, page, text);
        html.Append(PageInjection.Breadcrumbs(page.Breadcrumbs, text));
        var sidebar = page.Widgets?.Html(page.SidebarArea);
        if (sidebar is not null) html.Append("<div class=\"site-layout\">");
        html.Append("<main class=\"site-listing\">");
        // An author's page: the photo before the name, the links after the biography.
        if (page.Photo is { Length: > 0 } photo)
            html.Append("<img class=\"site-photo\" src=\"").Append(Encode(photo)).Append("\" alt=\"\" width=\"96\" height=\"96\">");
        html.Append("<h1>").Append(Encode(page.Heading)).Append("</h1>");
        if (page.Intro is { Length: > 0 } intro) html.Append("<p class=\"site-intro\">").Append(Encode(intro)).Append("</p>");
        Links(html, page);
        ListItems(html, page.Items, 2);
        Pager(html, page, text);
        if (page.Widgets?.Html(WidgetAreas.HomeAfterList) is { } afterList) html.Append(afterList);
        html.Append("</main>");
        if (sidebar is not null) Sidebar(html, page.Culture, sidebar);
        html.Append("</body></html>");
        return html.ToString();
    }

    /// <summary>A post laid out by a template keeps a reading width.</summary>
    private const string ArticleCss = ".site-region>article{max-width:42rem;margin-inline:auto}";

    /// <summary>The CSS of a page laid out by a template: rows of 12 columns, stacked on a narrow screen.</summary>
    private const string LayoutCss =
        ".site-row{display:grid;gap:1.5rem;grid-template-columns:minmax(0,1fr);margin-block:1.5rem;align-items:start}" +
        ".site-region{min-width:0}.site-region>:first-child{margin-block-start:0}.site-region>.site-list{margin-block:0}" +
        ".site-template .site-list{grid-template-columns:repeat(auto-fill,minmax(min(16rem,100%),1fr))}" +
        ".site-region>h2{font-size:1.35rem}" +
        "@media (min-width:48rem){.site-row{grid-template-columns:repeat(12,minmax(0,1fr))}" +
        ".site-w1{grid-column:span 1}.site-w2{grid-column:span 2}.site-w3{grid-column:span 3}.site-w4{grid-column:span 4}" +
        ".site-w5{grid-column:span 5}.site-w6{grid-column:span 6}.site-w7{grid-column:span 7}.site-w8{grid-column:span 8}" +
        ".site-w9{grid-column:span 9}.site-w10{grid-column:span 10}.site-w11{grid-column:span 11}.site-w12{grid-column:span 12}}";

    /// <summary>
    /// The rest of a list page that has a template, after the head: the same header, breadcrumbs, heading and description,
    /// then the template's rows. A region with nothing to show is left out.
    /// </summary>
    private static string Arranged(StringBuilder html, ListPageModel page, IReadOnlyList<IReadOnlyList<LayoutCell>> layout)
    {
        var text = SiteText.For(page.Culture);
        var rows = Rows(layout, text, page.Widgets, cell =>
        {
            foreach (var (region, items) in layout.SelectMany(r => r))
                if (region.Type == RegionTypes.Main) ListItems(cell, items, 2);
            Pager(cell, page, text);
        }, out var widgets);

        html.Append("<style>").Append(Css).Append(ListCss).Append(LayoutCss).Append(page.Photo is null && page.Links is null ? "" : AuthorCss)
            .Append(widgets ? WidgetCss : "").Append("</style></head><body>");
        Header(html, page, text);
        html.Append(PageInjection.Breadcrumbs(page.Breadcrumbs, text));
        html.Append("<main class=\"site-listing site-template\">");
        if (page.Photo is { Length: > 0 } photo)
            html.Append("<img class=\"site-photo\" src=\"").Append(Encode(photo)).Append("\" alt=\"\" width=\"96\" height=\"96\">");
        html.Append("<h1>").Append(Encode(page.Heading)).Append("</h1>");
        if (page.Intro is { Length: > 0 } intro) html.Append("<p class=\"site-intro\">").Append(Encode(intro)).Append("</p>");
        Links(html, page);
        html.Append(rows).Append("</main></body></html>");
        return html.ToString();
    }

    /// <summary>The rows of a template; <paramref name="main"/> writes the main region. A region with nothing is left out.</summary>
    private static StringBuilder Rows(IReadOnlyList<IReadOnlyList<LayoutCell>> layout, SiteText text, WidgetsPage? page,
        Action<StringBuilder> main, out bool widgets)
    {
        widgets = false;
        var rows = new StringBuilder();
        foreach (var row in layout)
        {
            var cells = new StringBuilder();
            foreach (var (region, items) in row)
            {
                var cell = new StringBuilder();
                switch (region.Type)
                {
                    case RegionTypes.Main:
                        main(cell);
                        break;
                    case RegionTypes.Posts:
                        if (region.Title is { } title) cell.Append("<h2>").Append(Encode(title)).Append("</h2>");
                        ListItems(cell, items, region.Title is null ? 2 : 3);
                        break;
                    case RegionTypes.Widgets:
                        if (region.Area is not { } area || page?.Html(area) is not { } inner) continue;
                        widgets = true;
                        if (area.EndsWith(".sidebar", StringComparison.Ordinal))
                            cell.Append("<aside class=\"site-sidebar\" aria-label=\"").Append(Encode(text.Sidebar)).Append("\">")
                                .Append(inner).Append("</aside>");
                        else cell.Append(inner);
                        break;
                    case RegionTypes.Text:
                        if (region.Text is not { } words) continue;
                        if (region.Title is { } heading) cell.Append("<h2>").Append(Encode(heading)).Append("</h2>");
                        Plain(cell, words);
                        break;
                }
                if (cell.Length > 0)
                    cells.Append("<div class=\"site-region site-w").Append(region.Width).Append("\">").Append(cell).Append("</div>");
            }
            if (cells.Length > 0) rows.Append("<div class=\"site-row\">").Append(cells).Append("</div>");
        }

        return rows;
    }

    /// <summary>The stylesheets of the posts' displays, before the page's own style, which has the last word.</summary>
    private static void Stylesheets(StringBuilder html, IReadOnlyList<string> stylesheets)
    {
        foreach (var stylesheet in stylesheets)
            html.Append("<link rel=\"stylesheet\" href=\"").Append(Encode(stylesheet)).Append("\">");
    }

    private static void Links(StringBuilder html, ListPageModel page)
    {
        if (page.Links is not { Count: > 0 } links) return;
        html.Append("<ul class=\"site-links\">");
        foreach (var link in links)
            html.Append("<li><a rel=\"me nofollow\" href=\"").Append(Encode(link.Url)).Append("\">").Append(Encode(link.Label)).Append("</a></li>");
        html.Append("</ul>");
    }

    private static void Header(StringBuilder html, ListPageModel page, SiteText text)
    {
        html.Append("<header class=\"site-head\"><a class=\"site-name\" href=\"").Append(Encode(page.HomeHref)).Append("\">")
            .Append(Encode(page.SiteName)).Append("</a>");
        var languages = (page.Alternates ?? []).Where(a => a.Language != Alternate.Default).ToList();
        if (languages.Count > 1)
        {
            html.Append("<nav class=\"site-langs\" aria-label=\"").Append(Encode(text.Languages)).Append("\"><ul>");
            foreach (var language in languages)
            {
                html.Append("<li>");
                if (string.Equals(language.Language, page.Culture, StringComparison.OrdinalIgnoreCase))
                    html.Append("<span aria-current=\"true\" lang=\"").Append(Encode(language.Language)).Append("\">")
                        .Append(Encode(SiteText.NameOf(language.Language))).Append("</span>");
                else
                    html.Append("<a href=\"").Append(Encode(language.Href)).Append("\" hreflang=\"").Append(Encode(language.Language))
                        .Append("\" lang=\"").Append(Encode(language.Language)).Append("\">").Append(Encode(SiteText.NameOf(language.Language))).Append("</a>");
                html.Append("</li>");
            }
            html.Append("</ul></nav>");
        }
        html.Append("</header>");
    }

    private static void ListItems(StringBuilder html, IReadOnlyList<SiteListEntry> items, int level)
    {
        html.Append("<ul class=\"site-list\">");
        foreach (var item in items)
        {
            // data-mb-page: the stylesheets' measures and colors hold inside it, and a card's columns follow the card's width.
            html.Append("<li data-mb-page>");
            // Content's list display, rendered by DynamicFields: its values are encoded there.
            if (item.Html is { Length: > 0 } itemHtml) html.Append(itemHtml);
            else
            {
                html.Append("<article><h").Append(level).Append("><a href=\"").Append(Encode(SiteAddress.Encode(item.Path))).Append("\">").Append(Encode(item.Title))
                    .Append("</a></h").Append(level).Append('>');
                if (item.Summary is { Length: > 0 } summary) html.Append("<p>").Append(Encode(summary)).Append("</p>");
                html.Append("</article>");
            }
            html.Append("</li>");
        }
        html.Append("</ul>");
    }

    private static void Pager(StringBuilder html, ListPageModel page, SiteText text)
    {
        if (page.Pages > 1)
        {
            html.Append("<nav class=\"site-pager\" aria-label=\"").Append(Encode(text.Pages)).Append("\">");
            if (page.Previous is { } previous)
                html.Append("<a rel=\"prev\" href=\"").Append(Encode(previous)).Append("\">").Append(Encode(text.Previous)).Append("</a>");
            html.Append("<span>").Append(Encode(text.PageOf(page.Page))).Append("</span>");
            if (page.Next is { } next)
                html.Append("<a rel=\"next\" href=\"").Append(Encode(next)).Append("\">").Append(Encode(text.Next)).Append("</a>");
            html.Append("</nav>");
        }
    }

    /// <summary>The CSS of the widgets and of the page's two columns (added only to a page that has widgets).</summary>
    private const string WidgetCss =
        ".site-layout{display:grid;gap:1.5rem;max-width:64rem;margin-inline:auto;padding-inline:1rem}" +
        ".site-layout>main{max-width:none;margin:0;padding-inline:0}" +
        "@media (min-width:48rem){.site-layout{grid-template-columns:minmax(0,1fr) 18rem;align-items:start}}" +
        ".mud-widget{margin-block:1.5rem 0;padding:1rem;border:1px solid #ddd;border-radius:.5rem}" +
        ".site-sidebar .mud-widget:first-child{margin-block-start:0}" +
        ".mud-widget-title{font-size:1.15rem;line-height:1.4;margin-block:0 .5rem}" +
        ".mud-widget ul{list-style:none;margin:0;padding:0}.mud-widget li+li{margin-block-start:.5rem}.mud-widget a{text-decoration:none}" +
        "@media (prefers-color-scheme:dark){.mud-widget{border-color:#333}}";

    /// <summary>The page's second column: the sidebar's widgets, then the end of the two-column wrapper.</summary>
    private static void Sidebar(StringBuilder html, string culture, string widgets) =>
        html.Append("<aside class=\"site-sidebar\" aria-label=\"").Append(Encode(SiteText.For(culture).Sidebar)).Append("\">")
            .Append(widgets).Append("</aside></div>");

    /// <summary>What a list page may load: its inline style, and the images of its posts' displays.</summary>
    public const string ListCsp = "default-src 'none'; style-src 'self' 'unsafe-inline'; img-src 'self' https: http: data:; font-src 'self' data:; base-uri 'none'; form-action 'none'; frame-ancestors 'self'";

    private static void Alternates(StringBuilder html, IReadOnlyList<Alternate>? alternates)
    {
        foreach (var alternate in alternates ?? [])
            html.Append("<link rel=\"alternate\" hreflang=\"").Append(Encode(alternate.Language)).Append("\" href=\"")
                .Append(Encode(alternate.Href)).Append("\">");
    }

    /// <summary>Links to the post in its other languages.</summary>
    private static void Switcher(StringBuilder html, string culture, IReadOnlyList<Alternate>? alternates)
    {
        var others = (alternates ?? []).Where(a => a.Language != Alternate.Default
                                                   && !string.Equals(a.Language, culture, StringComparison.OrdinalIgnoreCase)).ToList();
        if (others.Count == 0) return;
        html.Append("<nav class=\"meta\" aria-label=\"").Append(Encode(SiteText.For(culture).Languages)).Append("\">");
        for (var i = 0; i < others.Count; i++)
        {
            if (i > 0) html.Append(" · ");
            html.Append("<a href=\"").Append(Encode(others[i].Href)).Append("\" hreflang=\"").Append(Encode(others[i].Language))
                .Append("\" lang=\"").Append(Encode(others[i].Language)).Append("\">").Append(Encode(SiteText.NameOf(others[i].Language))).Append("</a>");
        }
        html.Append("</nav>");
    }

    public string Message(string culture, string title, string text)
    {
        var html = Head(culture, title, null, amp: false);
        html.Append("<meta name=\"robots\" content=\"noindex\">");
        Style(html, amp: false);
        html.Append("</head><body><main><h1>").Append(Encode(title)).Append("</h1><p>").Append(Encode(text))
            .Append("</p></main></body></html>");
        return html.ToString();
    }

    private static StringBuilder Head(string culture, string title, string? description, bool amp)
    {
        var html = new StringBuilder("<!doctype html><html ");
        if (amp) html.Append("amp ");
        html.Append("lang=\"").Append(Encode(culture)).Append("\" dir=\"").Append(SiteText.DirectionOf(culture)).Append("\">")
            .Append("<head><meta charset=\"utf-8\">");
        if (amp) html.Append("<script async src=\"https://cdn.ampproject.org/v0.js\"></script>");
        html.Append("<meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">")
            .Append("<title>").Append(Encode(title)).Append("</title>");
        if (description is not null) html.Append("<meta name=\"description\" content=\"").Append(Encode(description)).Append("\">");
        return html;
    }

    private static void Style(StringBuilder html, bool amp, bool widgets = false)
    {
        var extra = widgets ? WidgetCss : "";
        if (amp) html.Append(AmpBoilerplate).Append("<style amp-custom>").Append(Css).Append(extra).Append("</style>");
        else html.Append("<style>").Append(Css).Append(extra).Append("</style>");
    }

    /// <summary>The blocks under a document or a block, in their order.</summary>
    private void Blocks(StringBuilder html, JsonElement node, int depth)
    {
        var children = Property(node, "children");
        if (depth > MaxDepth || children.ValueKind != JsonValueKind.Array) return;
        foreach (var child in children.EnumerateArray())
        {
            var content = Property(child, "content");
            switch (Text(Property(child, "schemaId")))
            {
                case "block.heading":
                    if (Text(content, "text") is { } heading) html.Append("<h2>").Append(Encode(heading)).Append("</h2>");
                    break;
                case "block.text":
                    if (Text(content, "text") is { } line) Plain(html, line);
                    break;
                case "block.quote":
                    if (Text(content, "text") is { } quote)
                    {
                        html.Append("<blockquote>");
                        Plain(html, quote);
                        var by = string.Join(" · ", new[] { Text(content, "saidBy"), Text(content, "source") }.Where(v => v is not null));
                        if (by.Length > 0) html.Append("<p class=\"meta\">").Append(Encode(by)).Append("</p>");
                        html.Append("</blockquote>");
                    }
                    break;
                default:
                    if (content.ValueKind == JsonValueKind.Object)
                        foreach (var value in content.EnumerateObject())
                            if (Text(value.Value) is { } text && (BodyKeys.Contains(value.Name) || IsMarkup(text)))
                                Formatted(html, text);
                    break;
            }
            Blocks(html, child, depth + 1);
        }
    }

    private void Formatted(StringBuilder html, string text)
    {
        if (IsMarkup(text)) html.Append("<div>").Append(sanitizer.Sanitize(text)).Append("</div>");
        else Plain(html, text);
    }

    /// <summary>Plain text: encoded, a paragraph at each blank line, a line break at each other one.</summary>
    private static void Plain(StringBuilder html, string text)
    {
        foreach (var paragraph in BlankLine().Split(text.ReplaceLineEndings("\n")))
            if (!string.IsNullOrWhiteSpace(paragraph))
                html.Append("<p>").Append(Encode(paragraph.Trim()).Replace("\n", "<br>", StringComparison.Ordinal)
                    .Replace("&#10;", "<br>", StringComparison.Ordinal)).Append("</p>");
    }

    private static bool IsMarkup(string text) => Markup().IsMatch(text);

    private static JsonElement Property(JsonElement node, string name) =>
        node.ValueKind == JsonValueKind.Object && node.TryGetProperty(name, out var value) ? value : default;

    private static string? Text(JsonElement node, string name) => Text(Property(node, name));

    private static string? Text(JsonElement value) => value.ValueKind == JsonValueKind.String ? Text(value.GetString()) : null;

    private static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private static string Encode(string value) => WebUtility.HtmlEncode(value);

    /// <summary>A closing tag or an element of formatted text: a lone "&lt;" in a sentence is not markup.</summary>
    [GeneratedRegex(@"</[a-zA-Z][^<>]*>|<(p|br|div|span|h[1-6]|ul|ol|li|a|strong|em|b|i|u|blockquote|table|hr|img|figure)(\s[^<>]*)?/?>", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 500)]
    private static partial Regex Markup();

    [GeneratedRegex(@"\n[ \t]*\n", RegexOptions.None, matchTimeoutMilliseconds: 500)]
    private static partial Regex BlankLine();
}

/// <summary>A page in another language (<c>hreflang</c>), or the <c>x-default</c> one; its address encoded.</summary>
public sealed record Alternate(string Language, string Href)
{
    public const string Default = "x-default";
}

/// <summary>A feed of a list page: its type (RSS or Atom), title and address.</summary>
public sealed record FeedLink(string Type, string Title, string Href)
{
    public const string Rss = "application/rss+xml";
    public const string Atom = "application/atom+xml";
}

/// <summary>A region of a page's template and, for a list, the posts it shows.</summary>
public sealed record LayoutCell(LayoutRegion Region, IReadOnlyList<SiteListEntry> Items);

/// <summary>What the site's page of a list shows (<see cref="DefaultTemplate.List"/>); addresses encoded.</summary>
public sealed class ListPageModel
{
    public required string Culture { get; init; }
    /// <summary>The <c>&lt;title&gt;</c>: Module.Seo's (" – page 2" included), or the site's own.</summary>
    public required string Title { get; init; }
    public string? Description { get; init; }
    /// <summary>The <c>&lt;h1&gt;</c>: the section's or tag's name, or the site's on the home page.</summary>
    public required string Heading { get; init; }
    /// <summary>The section's or tag's description, shown under the heading.</summary>
    public string? Intro { get; init; }
    /// <summary>An author's photo and links (author pages only).</summary>
    public string? Photo { get; init; }
    public IReadOnlyList<SiteProfileLink>? Links { get; init; }
    public required string Canonical { get; init; }
    public bool NoIndex { get; init; }
    public required IReadOnlyList<SiteListEntry> Items { get; init; }
    public int Page { get; init; } = 1;
    public int Pages { get; init; } = 1;
    public string? Previous { get; init; }
    public string? Next { get; init; }
    public IReadOnlyList<Crumb> Breadcrumbs { get; init; } = [];
    public IReadOnlyList<Alternate>? Alternates { get; init; }
    public IReadOnlyList<FeedLink> Feeds { get; init; } = [];
    /// <summary>The page's JSON-LD script.</summary>
    public string JsonLd { get; init; } = "";
    public required string SiteName { get; init; }
    public required string HomeHref { get; init; }
    /// <summary>The page's widgets (<see cref="WidgetAreas"/>); null: none, and the page is as it was without them.</summary>
    public WidgetsPage? Widgets { get; init; }
    /// <summary>The page's template, arranged (<see cref="SiteTemplates"/>); null: the built-in layout.</summary>
    public IReadOnlyList<IReadOnlyList<LayoutCell>>? Layout { get; init; }
    /// <summary>The area of the page's sidebar: <c>home.sidebar</c>, <c>section.sidebar</c> or <c>tag.sidebar</c>.</summary>
    public string SidebarArea { get; init; } = WidgetAreas.HomeSidebar;

    /// <summary>What draws the posts' displays (<see cref="SiteOptions.ListStylesheets"/>).</summary>
    public IReadOnlyList<string> Stylesheets { get; init; } = [];
}
