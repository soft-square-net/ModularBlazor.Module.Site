using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using soft.square.net.WebApi.Modules.Site.UseCases.Seo;

namespace soft.square.net.WebApi.Modules.Site.UseCases.Pages;

/// <summary>What the site knows of a post page that its designed head may not: the section, when the post's version went live, the publisher.</summary>
/// <param name="Trail">Home › Section › Post with absolute addresses; the last step is the page itself.</param>
/// <param name="Category">The post's section: the article's <c>articleSection</c>, and <c>isPartOf</c> the section's page.</param>
/// <param name="Modified">When the version readers see went live: the article's <c>dateModified</c>, where it has none and the
/// article's <c>datePublished</c> is not later.</param>
/// <param name="Publisher">The publication (Module.Seo's profile) as the article's <c>publisher</c>; null: the article keeps its own.</param>
/// <param name="Language">The page's language: the article's <c>inLanguage</c>, where it has none.</param>
/// <param name="Article">The article of a page the site writes itself (<see cref="JsonLdPage.Article"/>); used only when the head has none.</param>
public sealed record PostJsonLd(IReadOnlyList<Crumb> Trail, JsonLdCategory? Category, DateTimeOffset? Modified, PublisherInfo? Publisher, string? Language, JsonObject? Article = null)
{
    /// <summary>The post's concepts, for its <c>keywords</c>, <c>about</c> and <c>mentions</c>; empty: those stay as the head has them.</summary>
    public IReadOnlyList<JsonLdConcept> Concepts { get; init; } = [];

    /// <summary>Who wrote it, for <c>author</c>; empty: that stays as the head has it.</summary>
    public IReadOnlyList<JsonLdAuthor> Authors { get; init; } = [];
}

/// <summary>The publisher as the site writes it: an <c>@id</c> every page of the site shares, its name, address, logo and profiles.</summary>
public sealed record PublisherInfo(string Id, string Url, string? Name, string? AlternateName = null, SeoImage? Logo = null,
    IReadOnlyList<string>? SameAs = null)
{
    /// <summary>The publisher of a site: its address is the site's origin, its logo (a path or an address) is made absolute.</summary>
    public static PublisherInfo? Of(string origin, SeoProfile? profile, string? fallbackName)
    {
        var name = string.IsNullOrWhiteSpace(profile?.Name) ? fallbackName : profile.Name;
        var logo = profile?.Logo is { Url.Length: > 0 } image && Absolute(origin, image.Url) is { } url
            ? new SeoImage(url, image.Width, image.Height)
            : null;
        return string.IsNullOrWhiteSpace(name) ? null : new PublisherInfo(origin + "/#publisher", origin + "/", name.Trim(),
            profile?.AlternateName, logo, profile?.SameAs?.Where(s => Uri.TryCreate(s, UriKind.Absolute, out var u) && u.Scheme is "http" or "https").ToList());
    }

    // A path is checked first: on Linux "/files/x.png" parses as an absolute file:// address.
    private static string? Absolute(string origin, string address) =>
        address.StartsWith('/') ? address.StartsWith("//", StringComparison.Ordinal) ? null : origin + address
        : Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" ? address
        : null;
}

/// <summary>
/// A post page's JSON-LD as one <c>&lt;script type="application/ld+json"&gt;</c> in its head, on the web page and on the
/// AMP page alike. The designed page brings the article (ContentDesigner: DynamicFields' <c>PageHead</c>); the site adds
/// what only it knows (the breadcrumb trail, the section, the publication's logo, when the version went live) and writes
/// every parsed block of the head, article and trail, as one <c>@graph</c>.
/// <list type="bullet">
/// <item>A block that does not parse is left as it was; a trail the page already has is not written twice.</item>
/// <item>Values the article has are never replaced: the site only fills what is missing (its publisher's logo, <c>url</c>,
/// <c>sameAs</c>; <c>dateModified</c>; <c>articleSection</c>; <c>inLanguage</c>).</item>
/// <item>The post's concepts are written whole (<see cref="JsonLdConcepts"/>), on a recipe or a review as on an article.</item>
/// <item>No <c>null</c>, empty string, empty list or empty object is written.</item>
/// <item>Letters (Arabic) are written as they are; <c>&lt;</c>, <c>&gt;</c>, <c>&amp;</c> and the line separators U+2028 and
/// U+2029 are escaped (<see cref="SiteJsonLd.Script"/>), so no value can end the script.</item>
/// </list>
/// </summary>
public static partial class JsonLdPage
{
    public static string Apply(string html, PostJsonLd page)
    {
        var headEnd = html.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
        if (headEnd < 0) return html;

        var nodes = new List<JsonObject>();
        var parsed = new List<Match>();
        foreach (Match match in LdScript().Matches(html))
        {
            if (match.Index >= headEnd) break;
            if (!TryNodes(match.Groups[1].Value, nodes)) continue;
            parsed.Add(match);
        }

        // Nothing empty is written: a node left with nothing but its type is no node (so an empty trail is no trail).
        nodes = [.. nodes.Select(n => Prune(n, root: true)).OfType<JsonObject>().Where(n => !HasType(n, "BreadcrumbList") || n["itemListElement"] is not null)];
        if (page.Article is not null && !nodes.Any(IsArticle)) nodes.Insert(0, page.Article.DeepClone().AsObject());
        if (!nodes.Any(n => HasType(n, "BreadcrumbList")))
            nodes.Add(SiteJsonLd.BreadcrumbList(page.Trail).Without("@context"));
        foreach (var node in nodes.Where(n => IsArticle(n)))
            Complete(node, page);
        // The post itself: the article, or the recipe, review... the design says this page is about.
        if ((nodes.FirstOrDefault(IsArticle) ?? nodes.FirstOrDefault(n => n["mainEntityOfPage"] is not null)) is { } work)
        {
            JsonLdConcepts.Complete(work, page.Concepts);
            JsonLdRelations.Authors(work, page.Authors);
            if (page.Category is { } category) JsonLdRelations.Category(work, category);
        }
        var script = SiteJsonLd.Script(SiteJsonLd.Graph([.. nodes.Select(n => Prune(n, root: true)).OfType<JsonObject>()]));

        // The first parsed block's place takes the one script; the other parsed blocks go.
        if (parsed.Count == 0) return html.Insert(headEnd, script);
        var result = new StringBuilder(html.Length + script.Length);
        var from = 0;
        for (var i = 0; i < parsed.Count; i++)
        {
            result.Append(html, from, parsed[i].Index - from);
            if (i == 0) result.Append(script);
            from = parsed[i].Index + parsed[i].Length;
        }
        return result.Append(html, from, html.Length - from).ToString();
    }

    /// <summary>
    /// The article of a page the site writes itself, from the post's own values: its headline, summary, address, language
    /// when it went live, and its authors with their pages. A post of this page has no image or kind's schema.org type the
    /// site could name, so the type is <c>Article</c> and those are left out.
    /// </summary>
    /// <param name="absolute">A site path as a full address.</param>
    public static JsonObject Article(Sources.SitePost post, string headline, string url, string language, Func<string, string> absolute) => new()
    {
        ["@type"] = "Article",
        ["@id"] = url + "#article",
        ["url"] = url,
        ["mainEntityOfPage"] = new JsonObject { ["@type"] = "WebPage", ["@id"] = url },
        ["headline"] = headline,
        ["description"] = post.Summary,
        ["author"] = post.Authors.Count == 0 ? null : new JsonArray([.. post.Authors.Select(a => new JsonObject
        {
            ["@type"] = "Person",
            ["name"] = a.Name,
            ["url"] = SitePages.AuthorPath(a, language) is { } path ? absolute(path) : null
        })]),
        ["datePublished"] = post.PublishedAt.ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture),
        ["inLanguage"] = language
    };

    /// <summary>The nodes of a block (an object, its <c>@graph</c>, or a list of objects) without their <c>@context</c>; false when it does not parse.</summary>
    private static bool TryNodes(string json, List<JsonObject> into)
    {
        JsonNode? ld;
        try { ld = JsonNode.Parse(json); }
        catch (JsonException) { return false; }
        var found = new List<JsonObject>();
        switch (ld)
        {
            case JsonObject { } obj when obj["@graph"] is JsonArray graph:
                found.AddRange(graph.OfType<JsonObject>());
                break;
            case JsonObject obj:
                found.Add(obj);
                break;
            case JsonArray list:
                found.AddRange(list.OfType<JsonObject>());
                break;
        }
        if (found.Count == 0) return false;
        foreach (var node in found) into.Add(node.DeepClone().AsObject().Without("@context"));
        return true;
    }

    private static void Complete(JsonObject article, PostJsonLd page)
    {
        if (page.Category is { } category) JsonLdRelations.Section(article, category);
        if (page.Language is { Length: > 0 } language && Empty(article["inLanguage"])) article["inLanguage"] = language;
        if (page.Modified is { } modified && Empty(article["dateModified"])
            && !(article["datePublished"] is JsonValue p && p.TryGetValue<string>(out var published)
                 && DateTimeOffset.TryParse(published, CultureInfo.InvariantCulture, DateTimeStyles.None, out var first) && first > modified))
            article["dateModified"] = modified.ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);
        if (page.Publisher is { } publisher) Publisher(article, publisher);
    }

    /// <summary>The article's own publisher is kept; the site adds what it lacks. Without one, the site's.</summary>
    private static void Publisher(JsonObject article, PublisherInfo publisher)
    {
        if (article["publisher"] is JsonObject own)
        {
            if (Empty(own["@id"])) own["@id"] = publisher.Id;
            if (Empty(own["@type"])) own["@type"] = "NewsMediaOrganization";
            if (Empty(own["name"])) own["name"] = publisher.Name;
            if (Empty(own["url"])) own["url"] = publisher.Url;
            if (Empty(own["logo"])) own["logo"] = Logo(publisher.Logo);
            if (Empty(own["sameAs"])) own["sameAs"] = SameAs(publisher.SameAs);
            if (Empty(own["alternateName"])) own["alternateName"] = publisher.AlternateName;
        }
        else if (Empty(article["publisher"])) article["publisher"] = SiteJsonLd.Publisher(publisher).Without("@context");
    }

    public static JsonObject? Logo(SeoImage? logo)
    {
        if (logo is null) return null;
        var image = new JsonObject { ["@type"] = "ImageObject", ["url"] = logo.Url };
        if (logo.Width is > 0 and var w) image["width"] = w;
        if (logo.Height is > 0 and var h) image["height"] = h;
        return image;
    }

    public static JsonArray? SameAs(IReadOnlyList<string>? sameAs) =>
        sameAs is { Count: > 0 } ? new JsonArray([.. sameAs.Select(s => (JsonNode)JsonValue.Create(s)!)]) : null;

    internal static bool Empty(JsonNode? node) => node switch
    {
        null => true,
        JsonValue value => value.TryGetValue<string>(out var text) && string.IsNullOrWhiteSpace(text),
        JsonArray list => list.Count == 0,
        JsonObject obj => obj.Count == 0,
        _ => false
    };

    /// <summary>
    /// The node without any <c>null</c>, empty string, empty list or empty object, at any depth (numbers and booleans stay);
    /// a nested object left with only its type goes too. A node of the graph (<paramref name="root"/>) stays while it has its type.
    /// </summary>
    private static JsonNode? Prune(JsonNode? node, bool root = false)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var (name, value) in obj.ToList())
                {
                    var kept = Prune(value);
                    if (kept is null) obj.Remove(name);
                    else if (!ReferenceEquals(kept, value)) obj[name] = kept;
                }
                // Only a type (or a context) left: nothing to say, unless it is a node of the graph itself.
                return obj.Count == 0 || !root && obj.All(p => p.Key is "@type" or "@context") ? null : obj;
            case JsonArray list:
                for (var i = list.Count - 1; i >= 0; i--)
                {
                    var kept = Prune(list[i]);
                    if (kept is null) list.RemoveAt(i);
                    else if (!ReferenceEquals(kept, list[i])) list[i] = kept;
                }
                return list.Count == 0 ? null : list;
            case JsonValue value when value.TryGetValue<string>(out var text):
                return string.IsNullOrWhiteSpace(text) ? null : value;
            default:
                return node;
        }
    }

    private static bool HasType(JsonObject node, string type) => node["@type"] switch
    {
        JsonValue v when v.TryGetValue<string>(out var t) => t == type,
        JsonArray a => a.Any(x => x is JsonValue v && v.TryGetValue<string>(out var t) && t == type),
        _ => false
    };

    private static bool IsArticle(JsonObject node) => node["@type"] switch
    {
        JsonValue v when v.TryGetValue<string>(out var t) => t.EndsWith("Article", StringComparison.Ordinal) || t == "BlogPosting",
        JsonArray a => a.Any(x => x is JsonValue v && v.TryGetValue<string>(out var t) && (t.EndsWith("Article", StringComparison.Ordinal) || t == "BlogPosting")),
        _ => false
    };

    private static JsonObject Without(this JsonObject node, string name)
    {
        node.Remove(name);
        return node;
    }

    [GeneratedRegex(@"<script\b[^>]*\btype\s*=\s*[""']application/ld\+json[""'][^>]*>(.*?)</script>",
        RegexOptions.IgnoreCase | RegexOptions.Singleline, matchTimeoutMilliseconds: 1000)]
    private static partial Regex LdScript();
}
