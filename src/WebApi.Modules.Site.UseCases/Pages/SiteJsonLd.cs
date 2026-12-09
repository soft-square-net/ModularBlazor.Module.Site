using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using soft.square.net.WebApi.Modules.Site.UseCases.Seo;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;

namespace soft.square.net.WebApi.Modules.Site.UseCases.Pages;

/// <summary>One step of a breadcrumb trail: its name in the page's language and its absolute address (none: the current page).</summary>
public sealed record Crumb(string Name, string? Url = null);

/// <summary>A page that lists posts: its own address (each page of a list is its own canonical), name, description, language.</summary>
public sealed record CollectionPageInfo(string Url, string Name, string? Description = null, string? Culture = null,
    SiteSubject? About = null, string? SiteUrl = null, string? SiteName = null);

/// <summary>
/// JSON-LD of the site's own pages (Module.Seo site-and-crawl.md, "Site pages"): <c>BreadcrumbList</c>, <c>ItemList</c>,
/// <c>CollectionPage</c> (section and tag pages, <c>about</c> the concept on a tag page), and <c>WebSite</c> with the
/// publisher (<c>NewsMediaOrganization</c>) on the home page. The same shapes as DynamicFields.Rendering's
/// <c>SiteJsonLd</c> (DynamicFields pull request 30), written here until a release of that package carries them.
/// </summary>
public static class SiteJsonLd
{
    public const string Context = "https://schema.org";

    /// <summary>A trail, Home first: each step a <c>ListItem</c> with its position, name and address (<c>item</c>).</summary>
    public static JsonObject BreadcrumbList(IEnumerable<Crumb> crumbs)
    {
        var list = new JsonArray();
        var position = 0;
        foreach (var crumb in crumbs)
        {
            if (string.IsNullOrWhiteSpace(crumb.Name)) continue;
            var item = new JsonObject { ["@type"] = "ListItem", ["position"] = ++position, ["name"] = crumb.Name.Trim() };
            if (crumb.Url is { Length: > 0 } url) item["item"] = url;
            list.Add(item);
        }
        return new JsonObject { ["@context"] = Context, ["@type"] = "BreadcrumbList", ["itemListElement"] = list };
    }

    /// <summary>The posts a page lists, by address, positions running on across pages from <paramref name="startPosition"/>.</summary>
    public static JsonObject ItemList(IEnumerable<string> urls, int startPosition = 1)
    {
        var list = new JsonArray();
        var position = Math.Max(1, startPosition) - 1;
        foreach (var url in urls)
            if (url is { Length: > 0 })
                list.Add(new JsonObject { ["@type"] = "ListItem", ["position"] = ++position, ["url"] = url });
        return new JsonObject { ["@context"] = Context, ["@type"] = "ItemList", ["itemListElement"] = list };
    }

    /// <summary>A section or tag page, with its trail and, as <c>mainEntity</c>, its list.</summary>
    public static JsonObject CollectionPage(CollectionPageInfo page, JsonObject? itemList = null, JsonObject? breadcrumb = null)
    {
        var ld = new JsonObject
        {
            ["@context"] = Context, ["@type"] = "CollectionPage", ["@id"] = page.Url, ["url"] = page.Url, ["name"] = page.Name
        };
        if (page.Description is { Length: > 0 } description) ld["description"] = description;
        if (page.Culture is { Length: > 0 } culture) ld["inLanguage"] = culture;
        if (page.SiteUrl is { Length: > 0 } || page.SiteName is { Length: > 0 })
        {
            var site = new JsonObject { ["@type"] = "WebSite" };
            if (page.SiteUrl is { Length: > 0 } siteUrl) site["url"] = siteUrl;
            if (page.SiteName is { Length: > 0 } siteName) site["name"] = siteName;
            ld["isPartOf"] = site;
        }
        if (page.About is { Name.Length: > 0 } about) ld["about"] = Thing(about);
        if (breadcrumb is not null) ld["breadcrumb"] = Nested(breadcrumb);
        if (itemList is not null) ld["mainEntity"] = Nested(itemList);
        return ld;
    }

    /// <summary>The site of a language (its home page) and its publisher. No <c>SearchAction</c>: the sitelinks search box is retired.</summary>
    public static JsonObject WebSite(string url, string name, string culture, string publisherId) => new()
    {
        ["@context"] = Context, ["@type"] = "WebSite", ["@id"] = url + "#website", ["url"] = url, ["name"] = name,
        ["inLanguage"] = culture, ["publisher"] = new JsonObject { ["@id"] = publisherId }
    };

    /// <summary>The publisher: its name, address and, when Module.Seo's publication profile has them, its other name, logo and profiles.</summary>
    public static JsonObject Publisher(string id, string url, string name) => Publisher(new PublisherInfo(id, url, name));

    /// <inheritdoc cref="Publisher(string, string, string)"/>
    public static JsonObject Publisher(PublisherInfo publisher)
    {
        var ld = new JsonObject
        {
            ["@context"] = Context, ["@type"] = "NewsMediaOrganization", ["@id"] = publisher.Id, ["name"] = publisher.Name, ["url"] = publisher.Url
        };
        if (!string.IsNullOrWhiteSpace(publisher.AlternateName)) ld["alternateName"] = publisher.AlternateName;
        if (JsonLdPage.Logo(publisher.Logo) is { } logo) ld["logo"] = logo;
        if (JsonLdPage.SameAs(publisher.SameAs) is { } sameAs) ld["sameAs"] = sameAs;
        return ld;
    }

    /// <summary>A concept or term: typed (<c>Thing</c> when it has no type), with its description and <c>sameAs</c>.</summary>
    public static JsonObject Thing(SiteSubject subject)
    {
        var thing = new JsonObject { ["@type"] = subject.Type is { Length: > 0 } type ? type : "Thing", ["name"] = subject.Name };
        if (subject.Description is { Length: > 0 } description) thing["description"] = description;
        if (subject.SameAs is { Count: > 0 } sameAs) thing["sameAs"] = new JsonArray([.. sameAs.Select(s => (JsonNode)s)]);
        return thing;
    }

    /// <summary>Several objects in one <c>@graph</c>.</summary>
    public static JsonObject Graph(params JsonObject[] nodes) => new()
    {
        ["@context"] = Context, ["@graph"] = new JsonArray([.. nodes.Select(n => (JsonNode)Nested(n))])
    };

    /// <summary>Arabic and other letters as they are; <see cref="Script"/> escapes what HTML would read.</summary>
    private static readonly JsonSerializerOptions Write = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// A <c>&lt;script type="application/ld+json"&gt;</c>, safe in a page: <c>&lt;</c>, <c>&gt;</c> and <c>&amp;</c> are
    /// escaped (JSON has them only inside strings), so no value can end the script.
    /// </summary>
    public static string Script(JsonNode ld) =>
        "<script type=\"application/ld+json\">" + ld.ToJsonString(Write).Replace("<", "\\u003c", StringComparison.Ordinal)
            .Replace(">", "\\u003e", StringComparison.Ordinal).Replace("&", "\\u0026", StringComparison.Ordinal)
            .Replace("\u2028", "\\u2028", StringComparison.Ordinal).Replace("\u2029", "\\u2029", StringComparison.Ordinal) + "</script>";

    private static JsonObject Nested(JsonObject node)
    {
        var copy = node.DeepClone().AsObject();
        copy.Remove("@context");
        return copy;
    }
}
