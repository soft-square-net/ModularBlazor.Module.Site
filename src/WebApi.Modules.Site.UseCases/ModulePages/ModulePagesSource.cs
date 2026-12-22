using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using soft.square.net.WebApi.Modules.Site.UseCases.Widgets;

namespace soft.square.net.WebApi.Modules.Site.UseCases.ModulePages;

/// <summary>
/// Pages a module serves on the public site (<c>Site:ModulePages:{key}</c>). Any module with an anonymous public API that
/// answers <see cref="ModulePage"/> can have pages under <c>/{language}/{prefix}/…</c> without Site knowing about it: Site
/// owns the address, the page's frame, head, JSON-LD and caching; the module owns what is inside. Off unless configured.
/// </summary>
public sealed class ModulePagesOptions
{
    /// <summary>False: no pages, the addresses are ordinary ones.</summary>
    public bool Enabled { get; set; }

    /// <summary>The address folder after the language: <c>/ar/properties</c>. One word, lower case.</summary>
    public string Prefix { get; set; } = "";

    /// <summary>
    /// The module's public pages endpoint, relative to the gateway, such as <c>api/realestate/public/pages</c>. Site calls
    /// <c>GET {Api}?lang=&amp;path=&amp;page=&amp;query=</c> with the tenant in <c>X-Tenant</c>.
    /// </summary>
    public string Api { get; set; } = "";

    /// <summary>
    /// True: the module's pages may hold <c>&lt;form method="post" action="{folder}/…"&gt;</c> and Site forwards the posted fields to the
    /// module (<c>POST {Api}?lang=&amp;base=&amp;path=</c>, JSON body <c>{ "fields": { name: value } }</c>). The module answers a page in the
    /// same JSON, plus an optional <c>status</c> (200, 400, 429 or 503). Off: a post form is refused as unsafe HTML and posts are 404.
    /// </summary>
    public bool AcceptForms { get; set; }

    /// <summary>The name of the section in the page's navigation, by language, when the module does not send one.</summary>
    public Dictionary<string, string> Titles { get; set; } = [];
}

/// <summary>The module's pages endpoint. Null when the module is not active for the tenant or has no page there; throws <see cref="Sources.SiteSourceException"/> when it cannot answer.</summary>
public interface IModulePagesSource
{
    /// <param name="folder">The module's folder on the site, encoded (<c>/ar/properties</c>): the base of every address in the module's HTML.</param>
    /// <param name="path">What follows the prefix, without a leading slash, such as <c>12</c> or <c>12/floor-plan</c> (empty for the module's home page).</param>
    /// <param name="query">The page's query string as the reader sent it (without <c>?</c> and without <c>page</c>, <c>lang</c>), at most <see cref="ModulePage.MaxQuery"/> characters.</param>
    Task<ModulePage?> GetAsync(ModulePagesOptions options, string language, string folder, string path, string query, int page, CancellationToken ct);

    /// <summary>
    /// A form posted to a module page (<see cref="ModulePagesOptions.AcceptForms"/>): the fields as the reader sent them (already
    /// limited in number and size). Null when the module has no such address; throws <see cref="Sources.SiteSourceException"/> when it cannot answer.
    /// </summary>
    Task<ModulePage?> PostAsync(ModulePagesOptions options, string language, string folder, string path, IReadOnlyDictionary<string, string> fields, CancellationToken ct);
}

/// <summary>An address inside the module's folder: <c>""</c> (the folder itself), <c>/12</c>, <c>?page=2</c> or <c>/12?x=1</c>.</summary>
public sealed record ModuleLink(string Name, string Path);

/// <summary>
/// One page of a module: <c>{ title, description?, section?, html, canonical?, previous?, next?, noindex?, breadcrumbs?: [{ name, path }],
/// jsonLd?: [ object ] }</c>. Every address is relative to the module's folder and checked to be one; the HTML is the module's
/// finished fragment, dropped (the page is a 502-like failure) when it could run script.
/// </summary>
public sealed partial record ModulePage(string Title, string? Description, string? Section, string Html, string? Canonical, string? Previous, string? Next, bool NoIndex,
    IReadOnlyList<ModuleLink> Breadcrumbs, IReadOnlyList<string> JsonLd)
{
    public const int MaxQuery = 512;

    /// <summary>The most fields, the longest field name and the longest value Site forwards from a posted form.</summary>
    public const int MaxFields = 30, MaxFieldName = 64, MaxFieldValue = 2000;

    /// <summary>The answer's status when the module sent one (a post): 200 unless it is 400, 429 or 503.</summary>
    public int Status { get; init; } = 200;
    private const int MaxJsonLd = 5;
    private const int MaxJsonLdLength = 20_000;

    /// <summary>A relative address: empty, or starting with one slash and/or a query; no scheme, no host, no <c>//</c>, no control or space.</summary>
    public static bool IsRelativeAddress(string? value) =>
        value is not null && value.Length <= 2000 && !value.StartsWith("//", StringComparison.Ordinal) && Address().IsMatch(value);

    /// <param name="folder">The module's folder (<c>/ar/properties</c>) when its post forms are accepted: they may then post to an address inside it. Null: no post form.</param>
    public static ModulePage Parse(string json, string? folder = null)
    {
        var root = JsonNode.Parse(json) as JsonObject ?? throw new JsonException("The page is not a JSON object.");
        var html = Str(root, "html");
        if (!IsSafeHtml(html, folder)) throw new JsonException("The page has no safe HTML.");
        var title = Str(root, "title").Trim();
        if (title.Length is 0 or > 300) throw new JsonException("The page has no title.");
        string? Link(string key) => Str(root, key) is { Length: > 0 } v ? (IsRelativeAddress(v) ? v : throw new JsonException($"The {key} address is not relative.")) : null;
        var crumbs = new List<ModuleLink>();
        if (root["breadcrumbs"] is JsonArray trail)
            foreach (var item in trail.OfType<JsonObject>().Take(10))
            {
                var path = Str(item, "path");
                if (!IsRelativeAddress(path)) throw new JsonException("A breadcrumb address is not relative.");
                crumbs.Add(new ModuleLink(Str(item, "name"), path));
            }
        var ld = new List<string>();
        if (root["jsonLd"] is JsonArray blocks)
            foreach (var block in blocks.OfType<JsonObject>().Take(MaxJsonLd))
            {
                var text = block.ToJsonString(); // escapes < > & so no value can end the script block
                if (text.Length <= MaxJsonLdLength) ld.Add(text);
            }
        return new ModulePage(title, Str(root, "description") is { Length: > 0 } d ? d : null, Str(root, "section") is { Length: > 0 } s ? s : null, html,
            Link("canonical"), Link("previous"), Link("next"), root["noindex"] is JsonValue n && n.TryGetValue<bool>(out var no) && no, crumbs, ld)
        {
            Status = root["status"] is JsonValue st && st.TryGetValue<int>(out var code) && code is 400 or 429 or 503 ? code : 200
        };
    }

    public const int MaxHtml = 150_000;

    /// <summary>
    /// False for HTML that is empty, too long, or holds a script, style, frame, object, other form than a plain
    /// <c>&lt;form method="get" action="/path"&gt;</c> to an address of the site, an event handler, a comment or a <c>javascript:</c> address.
    /// A search needs its form; nothing else of a form is let through.
    /// </summary>
    public static bool IsSafeHtml(string html, string? folder = null)
    {
        if (html.Length is 0 or > MaxHtml) return false;
        var rest = SafeForm().Replace(html, "");
        // A post form only inside the module's own folder, and only when the tenant accepts forms (a folder was given).
        if (folder is { Length: > 0 } && Regex.IsMatch(folder, "^/[A-Za-z0-9_%-]+(/[A-Za-z0-9_%-]+)*$"))
            rest = Regex.Replace(rest, "<form method=\"post\" action=\"" + Regex.Escape(folder) + "(/[^\"\\s<>\\\\?#]*)?\"( class=\"[A-Za-z0-9_ -]{1,100}\")?( id=\"[A-Za-z0-9_-]{1,100}\")?>", "", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(500));
        rest = rest.Replace("</form>", "", StringComparison.OrdinalIgnoreCase);
        return !Unsafe().IsMatch(rest);
    }

    [GeneratedRegex("<form method=\"get\" action=\"/(?!/)[^\"\\s<>\\\\]*\"( class=\"[A-Za-z0-9_ -]{1,100}\")?( id=\"[A-Za-z0-9_-]{1,100}\")?>", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]
    private static partial Regex SafeForm();

    [GeneratedRegex(@"<\s*(script|style|iframe|frame|object|embed|link|meta|base|form|svg|math|template|noscript)\b|<!--|\bon[a-z]+\s*=|\bform(action|method|target|enctype)\s*=|(java|vb)script\s*:|data\s*:\s*text/html",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]
    private static partial Regex Unsafe();

    private static string Str(JsonObject o, string key) => o[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";

    [GeneratedRegex(@"^(/[^\s?#\x00-\x1f\\]*)?(\?[^\s#\x00-\x1f\\]*)?$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]
    private static partial Regex Address();
}
