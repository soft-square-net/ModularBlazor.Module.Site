using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace soft.square.net.WebApi.Modules.Site.UseCases.Formats;

/// <summary>
/// The reader-side chooser: <c>site-formats.js</c> (an embedded resource, comments and indentation taken out), served at
/// <see cref="Path"/> with a version in its query so browsers may keep it, and what a post's page gets before
/// <c>&lt;/head&gt;</c>: its settings and features as an inert JSON block, then the script, deferred.
/// </summary>
public static partial class FormatScript
{
    /// <summary>The script's address on the site: one segment, so it can never be a post's address.</summary>
    public const string File = "site-formats.js";
    public const string Path = "/" + File;
    public const string ContentType = "text/javascript; charset=utf-8";

    private static readonly Lazy<(string Text, string Version)> Script = new(Load);

    public static string Text => Script.Value.Text;

    /// <summary>The script's address with its version, which changes with the script.</summary>
    public static string Url => Path + "?v=" + Script.Value.Version;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>What the page's script is told: the mode, the formats it may choose, the beacon and the post.</summary>
    public sealed record Config(string Mode, int Exploration, IReadOnlyList<string> Allowed, string? Beacon, string PublicId,
        string Culture, PostFeatures Features);

    /// <summary>
    /// The page with the chooser before its <c>&lt;/head&gt;</c>; unchanged when it has none. The JSON is escaped for HTML
    /// (no <c>&lt;</c>, <c>&gt;</c> or <c>&amp;</c> in it), so no value can end the block.
    /// </summary>
    public static string Inject(string html, Config config)
    {
        var head = html.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
        if (head < 0) return html;
        var block = "<script type=\"application/json\" id=\"site-formats\">" + JsonSerializer.Serialize(config, Json)
                    + "</script><script src=\"" + Url + "\" defer></script>";
        return html.Insert(head, block);
    }

    /// <summary>
    /// The default template's policy when the chooser runs: its own script, the variants and the beacon, and what a
    /// variant (a DynamicFields page) loads: the site's stylesheets and fonts, images and media over https.
    /// </summary>
    public static string PageCsp(Uri? beacon) =>
        "default-src 'none'; script-src 'self'; connect-src 'self'" + (beacon is null ? "" : " " + beacon.GetLeftPart(UriPartial.Authority))
        + "; style-src 'self' 'unsafe-inline'; img-src 'self' https: data:; media-src 'self' https:; font-src 'self' data:"
        + "; base-uri 'none'; form-action 'none'; frame-ancestors 'self'";

    /// <summary>
    /// A variant as served: whatever robots metas and canonical links the render carried taken out, then one
    /// <c>noindex</c> meta and the post's page as its canonical link, before <c>&lt;/head&gt;</c>.
    /// </summary>
    public static string Variant(string html, string canonical)
    {
        var head = html.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
        if (head < 0) return html;
        var inHead = RobotsOrCanonical().Replace(html[..head], "");
        return inHead + "<meta name=\"robots\" content=\"noindex\"><link rel=\"canonical\" href=\""
               + System.Net.WebUtility.HtmlEncode(canonical) + "\">" + html[head..];
    }

    [GeneratedRegex(@"<meta\b[^>]*\bname\s*=\s*[""']?robots[""']?[^>]*>|<link\b[^>]*\brel\s*=\s*[""']?canonical[""']?[^>]*>",
        RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000)]
    private static partial Regex RobotsOrCanonical();

    /// <summary>The display a DynamicFields page was rendered with: its root's <c>data-df-display</c>.</summary>
    public static string? DisplayOf(string html) => Display().Match(html) is { Success: true } m ? m.Groups[1].Value : null;

    [GeneratedRegex("data-df-display=\"([^\"]*)\"", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Display();

    private static (string, string) Load()
    {
        using var stream = typeof(FormatScript).Assembly.GetManifestResourceStream("site-formats.js")
                           ?? throw new InvalidOperationException("site-formats.js is not embedded in the module.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        // The source has block comments only, and no string holds "/*".
        var text = Comment().Replace(reader.ReadToEnd(), "");
        text = string.Join('\n', text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0)) + "\n";
        return (text, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)), 0, 6));
    }

    [GeneratedRegex(@"/\*.*?\*/", RegexOptions.Singleline)]
    private static partial Regex Comment();
}
