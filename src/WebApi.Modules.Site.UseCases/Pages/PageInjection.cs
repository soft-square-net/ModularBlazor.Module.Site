using System.Net;
using System.Text.Json.Nodes;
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

    /// <summary>
    /// The page with the site's own <c>amphtml</c> link (<paramref name="href"/>, absolute) in place of any it had: a
    /// designed page may carry an older AMP address. None (<paramref name="href"/> null) takes the link out.
    /// </summary>
    public static string WithAmpLink(string html, string? href)
    {
        html = WithoutAmpLink(html);
        return href is null ? html : InHead(html, "<link rel=\"amphtml\" href=\"" + Encode(href) + "\">");
    }

    /// <summary>
    /// The page with <c>articleSection</c> on each article of its JSON-LD (<c>NewsArticle</c>, <c>Article</c> and the
    /// other <c>…Article</c> types, alone or in an <c>@graph</c>) that has none. Scripts that do not parse, or hold no
    /// such article, are left exactly as they were.
    /// </summary>
    public static string WithArticleSection(string html, string? section)
    {
        if (string.IsNullOrWhiteSpace(section)) return html;
        return LdScript().Replace(html, match =>
        {
            JsonNode? ld;
            try { ld = JsonNode.Parse(match.Groups[1].Value); }
            catch (System.Text.Json.JsonException) { return match.Value; }
            return ld is not null && AddSection(ld, section.Trim()) ? SiteJsonLd.Script(ld) : match.Value;
        });
    }

    private static bool AddSection(JsonNode? node, string section)
    {
        switch (node)
        {
            case JsonArray array:
                var any = false;
                foreach (var item in array) any |= AddSection(item, section);
                return any;
            case JsonObject obj:
                if (obj["@graph"] is JsonArray graph) return AddSection(graph, section);
                if (!IsArticle(obj["@type"]) || obj.ContainsKey("articleSection")) return false;
                obj["articleSection"] = section;
                return true;
            default:
                return false;
        }
    }

    private static bool IsArticle(JsonNode? type) => type switch
    {
        JsonValue value when value.TryGetValue<string>(out var name) => name.EndsWith("Article", StringComparison.Ordinal),
        JsonArray names => names.Any(IsArticle),
        _ => false
    };

    /// <summary>
    /// The page with its keyword links to tag pages in <paramref name="language"/>'s folder: Module.Seo's linker writes
    /// <c>{tagPrefix}/{slug}</c>, and tag pages are at <c>/{language}{tagPrefix}/{slug}</c>. Other links stay as they are.
    /// </summary>
    public static string LocalizeKeywordLinks(string html, string? tagPrefix, string? language)
    {
        if (tagPrefix is null || language is null || !html.Contains("keyword-link", StringComparison.Ordinal)) return html;
        var from = "href=\"" + tagPrefix + "/";
        var to = "href=\"/" + Uri.EscapeDataString(language) + tagPrefix + "/";
        return Anchor().Replace(html, m => KeywordClass().IsMatch(m.Value) ? m.Value.Replace(from, to, StringComparison.Ordinal) : m.Value);
    }

    /// <summary>
    /// The names of the tags the page links to: the text of its keyword links to tag pages (<c>{tagPrefix}/{slug}</c>, with or
    /// without the language folder), in page order. Links to other places (a concept's <c>sameAs</c>) are not tags.
    /// </summary>
    public static IReadOnlyList<string> KeywordTags(string html, string? tagPrefix)
    {
        if (tagPrefix is null || !html.Contains("keyword-link", StringComparison.Ordinal)) return [];
        var names = new List<string>();
        foreach (Match m in KeywordAnchor().Matches(html))
        {
            var open = m.Groups[1].Value;
            if (!KeywordClass().IsMatch(open)) continue;
            var href = Href().Match(open);
            if (!href.Success || !IsTagLink(href.Groups[1].Value, tagPrefix)) continue;
            var name = WebUtility.HtmlDecode(InnerTags().Replace(m.Groups[2].Value, "")).Trim();
            if (name.Length > 0) names.Add(name);
        }
        return names;
    }

    /// <summary><c>{tagPrefix}/…</c>, or the same under a language folder (<c>/en{tagPrefix}/…</c>).</summary>
    private static bool IsTagLink(string href, string tagPrefix) =>
        href.StartsWith(tagPrefix + "/", StringComparison.Ordinal)
        || TagFolder().Match(href) is { Success: true } m && href[m.Length..].StartsWith(tagPrefix + "/", StringComparison.Ordinal);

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

    [GeneratedRegex(@"<a\s[^>]*>", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Anchor();

    [GeneratedRegex(@"<a(\s[^>]*)>(.*?)</a>", RegexOptions.IgnoreCase | RegexOptions.Singleline, matchTimeoutMilliseconds: 1000)]
    private static partial Regex KeywordAnchor();

    [GeneratedRegex(@"\shref\s*=\s*""([^""]*)""", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Href();

    /// <summary>A site path with a language folder: <c>/en/…</c>.</summary>
    [GeneratedRegex(@"^/[A-Za-z]{2,3}(?:-[A-Za-z0-9]+)*(?=/)", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex TagFolder();

    [GeneratedRegex(@"<[^>]*>", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex InnerTags();

    [GeneratedRegex(@"\sclass\s*=\s*""[^""]*(?<![\w-])keyword-link(?![\w-])[^""]*""", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000)]
    private static partial Regex KeywordClass();

    [GeneratedRegex(@"<body\b[^>]*>", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Body();

    [GeneratedRegex(@"<script\b[^>]*\btype\s*=\s*[""']application/ld\+json[""'][^>]*>(.*?)</script>",
        RegexOptions.IgnoreCase | RegexOptions.Singleline, matchTimeoutMilliseconds: 1000)]
    private static partial Regex LdScript();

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
