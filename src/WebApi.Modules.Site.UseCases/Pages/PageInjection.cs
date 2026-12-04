using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace soft.square.net.WebApi.Modules.Site.UseCases.Pages;

/// <summary>
/// What the site adds to a page it serves, designed or its own: the breadcrumbs (shown and as JSON-LD), the
/// <c>noindex</c> meta and the "staging" ribbon of a site that may not be indexed; and the <c>amphtml</c> link it takes
/// out while the tenant's AMP is off. The visible parts carry their own inline style, so they look the same on any design.
/// </summary>
public static partial class PageInjection
{
    public const string NoIndexMeta = "<meta name=\"robots\" content=\"noindex\">";

    /// <summary>The page with <paramref name="block"/> before its <c>&lt;/head&gt;</c>; unchanged when it has none.</summary>
    public static string InHead(string html, string block)
    {
        var head = html.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
        return head < 0 || block.Length == 0 ? html : html.Insert(head, block);
    }

    /// <summary>The page with <paramref name="block"/> right after its <c>&lt;body&gt;</c> tag; unchanged when it has none.</summary>
    public static string AtBodyStart(string html, string block)
    {
        if (block.Length == 0 || Body().Match(html) is not { Success: true } body) return html;
        return html.Insert(body.Index + body.Length, block);
    }

    /// <summary>The page without its <c>&lt;link rel="amphtml"&gt;</c>.</summary>
    public static string WithoutAmpLink(string html) => AmpLink().Replace(html, "");

    /// <summary>The trail as a navigation (each step a link but the last, the current page), in the page's language.</summary>
    public static string Breadcrumbs(IReadOnlyList<Crumb> crumbs, SiteText text)
    {
        if (crumbs.Count == 0) return "";
        var html = new StringBuilder("<nav class=\"site-crumbs\" aria-label=\"").Append(Encode(text.Breadcrumbs))
            .Append("\" style=\"font:.9rem/1.5 system-ui,-apple-system,'Segoe UI',Tahoma,Arial,sans-serif;max-width:64rem;margin-inline:auto;padding:.5rem 1rem\">")
            .Append("<ol style=\"list-style:none;margin:0;padding:0;display:flex;flex-wrap:wrap;gap:.35rem\">");
        for (var i = 0; i < crumbs.Count; i++)
        {
            var crumb = crumbs[i];
            var last = i == crumbs.Count - 1;
            html.Append(last ? "<li aria-current=\"page\">" : "<li>");
            if (!last && crumb.Url is { } url) html.Append("<a href=\"").Append(Encode(url)).Append("\">").Append(Encode(crumb.Name)).Append("</a>");
            else html.Append(Encode(crumb.Name));
            // U+203A is mirrored: it points the reading way in right-to-left pages too.
            if (!last) html.Append("<span aria-hidden=\"true\" style=\"margin-inline-start:.35rem\">›</span>");
            html.Append("</li>");
        }
        return html.Append("</ol></nav>").ToString();
    }

    /// <summary>The ribbon of a site search engines may not index.</summary>
    public static string Ribbon(SiteText text) =>
        "<div class=\"site-staging\" role=\"note\" style=\"position:sticky;top:0;z-index:2147483647;background:#b45309;color:#fff;" +
        "font:600 .85rem/1.4 system-ui,-apple-system,'Segoe UI',Tahoma,Arial,sans-serif;text-align:center;padding:.3rem .75rem\">" +
        Encode(text.Staging) + "</div>";

    private static string Encode(string value) => WebUtility.HtmlEncode(value);

    [GeneratedRegex(@"<body\b[^>]*>", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Body();

    [GeneratedRegex(@"<link\b[^>]*\brel\s*=\s*[""']?amphtml[""']?[^>]*>", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000)]
    private static partial Regex AmpLink();
}

/// <summary>
/// The site's absolute addresses for one request: on each language's host (Module.Seo's <c>hosts</c>), else the primary
/// host, else the site's address the request came on (<see cref="SiteRequest.BaseUrl"/>); site-root paths when none is known.
/// </summary>
public sealed class SiteUrls(Seo.SiteSettings settings, SiteRequest request)
{
    private string Scheme => request.Scheme == "http" ? "http" : "https";

    /// <summary><c>https://host</c> of a language's pages, or the request's site address, or empty.</summary>
    public string Origin(string? language) =>
        settings.HostOf(language) is { } host ? $"{Scheme}://{host}" : request.BaseUrl ?? "";

    /// <summary>The absolute address of an encoded site path (with its query, if any).</summary>
    public string Absolute(string? language, string encodedPath) => Origin(language) + encodedPath;

    /// <summary>A language's home page, <c>/{language}/</c>.</summary>
    public static string Home(string language) => "/" + Uri.EscapeDataString(language) + "/";
}
