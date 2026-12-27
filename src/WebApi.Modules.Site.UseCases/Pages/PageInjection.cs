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

    /// <summary>The page with <paramref name="block"/> just before its closing <c>&lt;/body&gt;</c>; at the end when it has none.</summary>
    public static string AtBodyEnd(string html, string block)
    {
        if (block.Length == 0) return html;
        var end = html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
        return end < 0 ? html + block : html.Insert(end, block);
    }

    /// <summary>
    /// True when a designed page already lists related posts: Module.Seo's <c>seo.related</c> node, the designer's
    /// <c>related-links</c> block or a widget. The site's own related list is then not added.
    /// </summary>
    public static bool HasRelatedList(string html) =>
        html.Contains("class=\"seo-related\"", StringComparison.Ordinal) || html.Contains("data-cd-related", StringComparison.Ordinal)
        || html.Contains("data-widget=\"related\"", StringComparison.Ordinal);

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
        html = EditorKeywordLinks(html, tagPrefix, language);
        if (tagPrefix is null || language is null || !html.Contains("keyword-link", StringComparison.Ordinal)) return html;
        var from = "href=\"" + tagPrefix + "/";
        var to = "href=\"/" + Uri.EscapeDataString(language) + tagPrefix + "/";
        return Anchor().Replace(html, m => KeywordClass().IsMatch(m.Value) ? m.Value.Replace(from, to, StringComparison.Ordinal) : m.Value);
    }

    /// <summary>
    /// The page with the keyword links its editors made (the rich text editor's keyword link button) pointing at the tag
    /// pages: they are stored as <c>/tags/{id}</c> (<see cref="EditorKeywordPath"/>), without the language or the tenant's own
    /// prefix, and become <c>/{language}{tagPrefix}/{id}</c>, which goes on to the keyword's current slug. On a site without tag
    /// pages only their words stay.
    /// </summary>
    private static string EditorKeywordLinks(string html, string? tagPrefix, string? language)
    {
        if (!html.Contains(EditorKeywordPath, StringComparison.Ordinal)) return html;
        return EditorKeywordAnchor().Replace(html, m =>
            tagPrefix is null ? m.Groups[3].Value
            : language is null ? m.Value
            : $"{m.Groups[1].Value}/{Uri.EscapeDataString(language)}{tagPrefix}/{m.Groups[2].Value}\">{m.Groups[3].Value}</a>");
    }

    /// <summary>Where an editor's keyword link points as it is stored, before the keyword's id: the platform's <c>KeywordLinks.Prefix</c>.</summary>
    public const string EditorKeywordPath = "/tags/";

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
            .Append("\" style=\"font:.9rem/1.5 system-ui,-apple-system,'Segoe UI',Tahoma,Arial,sans-serif;box-sizing:border-box;max-width:75rem;margin-inline:auto;padding:.5rem 1rem\">")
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

    /// <summary>
    /// The card of the match a report is about: the teams with the score, and the tournament as a link to its page
    /// (<paramref name="tournamentUrl"/>, a path of this site). Inline style, so it looks the same on any design; every value encoded.
    /// </summary>
    public static string MatchCard(string home, string away, int? homeScore, int? awayScore, string tournamentName, string tournamentUrl)
    {
        var score = homeScore is int h && awayScore is int a ? $"{h}–{a}" : "–";
        return "<aside class=\"site-match\" style=\"font:1rem/1.6 system-ui,-apple-system,'Segoe UI',Tahoma,Arial,sans-serif;box-sizing:border-box;max-width:75rem;margin-inline:auto;padding:.5rem 1rem\">" +
            "<p style=\"margin:0;font-weight:600\"><bdi>" + Encode(home) + "</bdi> <span dir=\"ltr\">" + score + "</span> <bdi>" + Encode(away) + "</bdi></p>" +
            "<p style=\"margin:0\"><a href=\"" + Encode(tournamentUrl) + "\"><bdi>" + Encode(tournamentName) + "</bdi></a></p></aside>";
    }

    /// <summary>The note under a corrected post's header: when the desk put the corrected version out.</summary>
    public static string CorrectionNote(SiteText text, DateTimeOffset at) =>
        "<div class=\"site-correction\" role=\"note\" data-correction style=\"background:#fef3c7;color:#78350f;border:1px solid #f59e0b;" +
        "font:600 .9rem/1.5 system-ui,-apple-system,'Segoe UI',Tahoma,Arial,sans-serif;padding:.5rem .9rem;margin:.75rem auto;max-width:60rem\"><time datetime=\"" +
        at.ToString("yyyy-MM-ddTHH:mm:ssK", System.Globalization.CultureInfo.InvariantCulture) + "\">" + Encode(text.CorrectedOn(at)) + "</time></div>";

    /// <summary>The ribbon of a site search engines may not index.</summary>
    public static string Ribbon(SiteText text) =>
        "<div class=\"site-staging\" role=\"note\" style=\"position:sticky;top:0;z-index:2147483647;background:#b45309;color:#fff;" +
        "font:600 .85rem/1.4 system-ui,-apple-system,'Segoe UI',Tahoma,Arial,sans-serif;text-align:center;padding:.3rem .75rem\">" +
        Encode(text.Staging) + "</div>";

    /// <summary>The box a lead image without a known size holds until it loads (its own ratio takes over then).</summary>
    public const string LeadImageFallbackStyle = "aspect-ratio:auto 16/9;width:100%;height:auto";

    /// <summary>
    /// The page's lead image (the renderer's <c>data-df-role="lead-image"</c> <c>&lt;img&gt;</c>) reserves its space, so the
    /// text under it does not jump when it loads. An image that already has <c>width</c> or <c>height</c> is left alone.
    /// Otherwise its size is the one the page's own JSON-LD gives for the same file (an <c>ImageObject</c> with
    /// <c>url</c>, <c>width</c> and <c>height</c>: the renderer writes it from Storage's image info); with none, a 16:9 box
    /// (<see cref="LeadImageFallbackStyle"/>). Only the first lead image of a web page; the AMP page's <c>amp-img</c> is
    /// responsive already.
    /// </summary>
    public static string WithLeadImageSpace(string html)
    {
        if (!html.Contains("lead-image", StringComparison.Ordinal)) return html;
        var tag = LeadImg().Match(html);
        if (!tag.Success) return html;
        var attributes = tag.Value;
        if (Dimension().IsMatch(attributes)) return html;

        string add;
        var size = LeadImageSize(html, SrcOf(attributes));
        if (size is { } s) add = $" width=\"{s.Width}\" height=\"{s.Height}\"";
        else add = "";
        var style = size is null ? LeadImageFallbackStyle : "max-width:100%;height:auto";
        var open = attributes[..^1].TrimEnd('/', ' ');
        var selfClosing = attributes.EndsWith("/>", StringComparison.Ordinal);
        var existing = StyleAttribute().Match(open);
        string rebuilt;
        if (existing.Success)
            rebuilt = open.Remove(existing.Index, existing.Length)
                      + add + " style=\"" + style + ";" + existing.Groups[1].Value.Trim().TrimEnd(';') + "\"";
        else rebuilt = open + add + " style=\"" + style + "\"";
        rebuilt += selfClosing ? " />" : ">";
        return html.Remove(tag.Index, tag.Length).Insert(tag.Index, rebuilt);
    }

    private static string? SrcOf(string imgTag) => ImgSrc().Match(imgTag) is { Success: true } m ? WebUtility.HtmlDecode(m.Groups[1].Value) : null;

    /// <summary>The size the head's JSON-LD gives the image at <paramref name="src"/> (compared by path), or null.</summary>
    private static (int Width, int Height)? LeadImageSize(string html, string? src)
    {
        if (src is null) return null;
        var wanted = PathOf(src);
        foreach (Match script in LdScript().Matches(html))
        {
            JsonNode? root;
            try { root = JsonNode.Parse(script.Groups[1].Value); }
            catch (System.Text.Json.JsonException) { continue; }
            if (Find(root, wanted, 0) is { } found) return found;
        }
        return null;
    }

    private static (int, int)? Find(JsonNode? node, string wanted, int depth)
    {
        if (depth > 12) return null;
        switch (node)
        {
            case JsonObject o:
                if (o["url"] is JsonValue u && u.TryGetValue<string>(out var url) && PathOf(url) == wanted
                    && Positive(o["width"]) is { } w && Positive(o["height"]) is { } h)
                    return (w, h);
                foreach (var (_, child) in o)
                    if (Find(child, wanted, depth + 1) is { } inner) return inner;
                return null;
            case JsonArray a:
                foreach (var child in a)
                    if (Find(child, wanted, depth + 1) is { } inner) return inner;
                return null;
            default:
                return null;
        }
    }

    private static int? Positive(JsonNode? node)
    {
        if (node is not JsonValue v) return null;
        if (v.TryGetValue<int>(out var i)) return i > 0 ? i : null;
        if (v.TryGetValue<double>(out var d) && d >= 1 && d <= int.MaxValue && d == Math.Floor(d)) return (int)d;
        if (v.TryGetValue<string>(out var s) && int.TryParse(s, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) && n > 0) return n;
        return null;
    }

    /// <summary>An address without its scheme, host, query and fragment.</summary>
    internal static string PathOf(string address)
    {
        var end = address.IndexOfAny(['?', '#']);
        if (end >= 0) address = address[..end];
        if (Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https") return uri.AbsolutePath;
        return address.StartsWith("//", StringComparison.Ordinal) && Uri.TryCreate("https:" + address, UriKind.Absolute, out var rel) ? rel.AbsolutePath : address;
    }

    private static string Encode(string value) => WebUtility.HtmlEncode(value);

    [GeneratedRegex(@"<img\b[^>]*\bdata-df-role\s*=\s*[""']lead-image[""'][^>]*>", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000)]
    private static partial Regex LeadImg();

    [GeneratedRegex(@"\s(?:width|height)\s*=", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Dimension();

    [GeneratedRegex(@"\ssrc\s*=\s*[""']([^""']*)[""']", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000)]
    private static partial Regex ImgSrc();

    [GeneratedRegex(@"\sstyle\s*=\s*[""']([^""']*)[""']", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000)]
    private static partial Regex StyleAttribute();

    [GeneratedRegex(@"<a\s[^>]*>", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Anchor();

    [GeneratedRegex(@"<a(\s[^>]*)>(.*?)</a>", RegexOptions.IgnoreCase | RegexOptions.Singleline, matchTimeoutMilliseconds: 1000)]
    private static partial Regex KeywordAnchor();

    // The renderers write a link of the text with its address and nothing else.
    [GeneratedRegex(@"(<a href="")/tags/([0-9]{1,10})"">(.*?)</a>", RegexOptions.Singleline, matchTimeoutMilliseconds: 1000)]
    private static partial Regex EditorKeywordAnchor();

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
    internal static partial Regex LdScript();

    [GeneratedRegex(@"<link\b[^>]*\brel\s*=\s*[""']?amphtml[""']?[^>]*>", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000)]
    private static partial Regex AmpLink();
}

/// <summary>
/// The site's absolute addresses for one request: on each language's host (Module.Seo's <c>hosts</c>), else the primary
/// host, else the site's address the request came on (<see cref="SiteRequest.BaseUrl"/>); site-root paths when none is known.
/// Module.Seo's hosts carry no port: the one of the site's address is kept when it is the same host.
/// </summary>
public sealed class SiteUrls(Seo.SiteSettings settings, SiteRequest request)
{
    /// <summary><c>https://host</c>, with the port of the site's address (<see cref="SiteRequest.BaseUrl"/>) when that is this host.</summary>
    public static string OnHost(SiteRequest request, string host)
    {
        var scheme = request.Scheme == "http" ? "http" : "https";
        return Uri.TryCreate(request.BaseUrl, UriKind.Absolute, out var site) && !site.IsDefaultPort
               && string.Equals(site.Host, host, StringComparison.OrdinalIgnoreCase)
            ? $"{scheme}://{host}:{site.Port}"
            : $"{scheme}://{host}";
    }

    /// <summary><c>https://host</c> of a language's pages, or the request's site address, or empty.</summary>
    public string Origin(string? language) =>
        settings.HostOf(language) is { } host ? OnHost(request, host) : request.BaseUrl ?? "";

    /// <summary>The absolute address of an encoded site path (with its query, if any).</summary>
    public string Absolute(string? language, string encodedPath) => Origin(language) + encodedPath;

    /// <summary>A language's home page, <c>/{language}/</c>.</summary>
    public static string Home(string language) => "/" + Uri.EscapeDataString(language) + "/";
}
