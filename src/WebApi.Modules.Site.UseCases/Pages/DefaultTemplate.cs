using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;

namespace soft.square.net.WebApi.Modules.Site.UseCases.Pages;

/// <summary>
/// The plain page of a published post that has no published design, as a responsive page or an AMP page, and the site's
/// error pages. Every value of the post is HTML-encoded; formatted text goes through <see cref="RichTextSanitizer"/>.
/// <para>The published document comes without its field definitions (an anonymous reader cannot read them), so the page
/// shows what is surely text: the title, the summary, the body values of the standard fields, the text of the post's
/// blocks and any other value that holds markup. Other values (names, dates, ids, choices, files) are left out, and so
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

    /// <param name="canonical">The canonical link, a site-root path, already encoded.</param>
    /// <param name="ampLink">The AMP page's link, encoded; left out on the AMP page itself.</param>
    public string Post(SitePost post, string culture, bool amp, string canonical, string? ampLink)
    {
        var root = Property(post.Document, "content");
        var summary = Text(post.Summary) ?? Text(root, "description");
        // A translation is in the document's values; the post's title stays in its own language.
        var title = Text(root, "headline") ?? Text(root, "title") ?? post.Title;
        var html = Head(culture, title, summary, amp);
        html.Append("<link rel=\"canonical\" href=\"").Append(Encode(canonical)).Append("\">");
        if (!amp && ampLink is not null) html.Append("<link rel=\"amphtml\" href=\"").Append(Encode(ampLink)).Append("\">");
        Style(html, amp);
        html.Append("</head><body><main><article><h1>").Append(Encode(title)).Append("</h1>");
        var date = post.PublishedAt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        html.Append("<p class=\"meta\">").Append(Encode(SiteText.For(culture).Published))
            .Append(": <time datetime=\"").Append(post.PublishedAt.ToString("yyyy-MM-ddTHH:mm:ssK", CultureInfo.InvariantCulture))
            .Append("\" dir=\"ltr\">").Append(date).Append("</time></p>");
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
        html.Append("</article></main></body></html>");
        return html.ToString();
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

    private static void Style(StringBuilder html, bool amp)
    {
        if (amp) html.Append(AmpBoilerplate).Append("<style amp-custom>").Append(Css).Append("</style>");
        else html.Append("<style>").Append(Css).Append("</style>");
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
