using Ganss.Xss;

namespace soft.square.net.WebApi.Modules.Site.UseCases.Pages;

/// <summary>
/// Makes a post's formatted text safe for the public site, by an allow list (HtmlSanitizer, which parses the markup as a
/// browser does and writes it again): text structure and links only. No script, style, frame, form, image or media
/// element, no style, class, id, data or event attribute, and links only to http, https and mailto addresses or relative
/// ones. What remains is also valid in an AMP page.
/// </summary>
public sealed class RichTextSanitizer
{
    private static readonly string[] Tags =
    [
        "p", "br", "hr", "h2", "h3", "h4", "h5", "h6", "ul", "ol", "li", "blockquote", "pre", "code",
        "strong", "b", "em", "i", "u", "s", "del", "ins", "sub", "sup", "mark", "small", "span", "div", "a",
        "table", "caption", "thead", "tbody", "tfoot", "tr", "th", "td"
    ];

    private static readonly string[] Attributes = ["href", "dir", "lang", "title", "colspan", "rowspan"];

    /// <summary>Elements whose text is not text of the page: dropped with what they hold, not unwrapped.</summary>
    private static readonly HashSet<string> Dropped = new(StringComparer.OrdinalIgnoreCase)
    {
        "script", "style", "template", "noscript", "iframe", "object", "embed", "svg", "math", "form", "select",
        "textarea", "button", "title", "head", "noembed", "noframes", "plaintext", "xmp"
    };

    private readonly HtmlSanitizer _sanitizer;

    public RichTextSanitizer()
    {
        var options = new HtmlSanitizerOptions
        {
            AllowedTags = new HashSet<string>(Tags, StringComparer.OrdinalIgnoreCase),
            AllowedAttributes = new HashSet<string>(Attributes, StringComparer.OrdinalIgnoreCase),
            AllowedSchemes = new HashSet<string>(["http", "https", "mailto"], StringComparer.OrdinalIgnoreCase),
            UriAttributes = new HashSet<string>(["href"], StringComparer.OrdinalIgnoreCase),
            AllowedCssProperties = new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            AllowedAtRules = new HashSet<AngleSharp.Css.Dom.CssRuleType>()
        };
        _sanitizer = new HtmlSanitizer(options) { KeepChildNodes = true };
        _sanitizer.AllowDataAttributes = false;
        _sanitizer.RemovingTag += (_, e) =>
        {
            if (Dropped.Contains(e.Tag.LocalName)) e.Tag.InnerHtml = "";
        };
    }

    public string Sanitize(string html) => _sanitizer.Sanitize(html);
}
