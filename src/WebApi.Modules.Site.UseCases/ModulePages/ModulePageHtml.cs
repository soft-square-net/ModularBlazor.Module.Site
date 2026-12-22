using System.Net;
using System.Text;
using soft.square.net.WebApi.Modules.Site.UseCases.Pages;

namespace soft.square.net.WebApi.Modules.Site.UseCases.ModulePages;

/// <summary>
/// A module's page as a whole HTML document: Site's frame (language, direction, head, canonical, JSON-LD, navigation, paging
/// links) around the module's fragment. Every value of Site's own is encoded; there is no script; the page is
/// <c>dir="rtl"</c> for Arabic. The fragment's own CSS classes are the module's to style: Site adds only a neutral base.
/// </summary>
public static class ModulePageHtml
{
    /// <summary>As the default page, plus the site's own and https images (a listing's photos) and a form to the site (a search).</summary>
    public const string Csp = "default-src 'none'; style-src 'unsafe-inline'; img-src 'self' https: data:; base-uri 'none'; form-action 'self'; frame-ancestors 'self'";

    private const string Css =
        "body{margin:0;font:1rem/1.6 system-ui,-apple-system,'Segoe UI',Tahoma,Arial,sans-serif;color:#1b1b1b;background:#fff}" +
        "main{max-width:64rem;margin-inline:auto;padding:1.25rem 1rem}h1{font-size:1.8rem;margin-block:0 .5rem}h2{font-size:1.3rem}" +
        "nav a,.paging a{margin-inline-end:1rem}img{max-width:100%;height:auto}.meta{color:#555}" +
        "@media (prefers-color-scheme:dark){body{color:#eee;background:#121212}.meta{color:#aaa}a{color:#8ab4f8}}";

    private static string E(string? value) => WebUtility.HtmlEncode(value ?? "");

    /// <param name="folder">The module's folder, encoded: <c>/ar/properties</c>.</param>
    /// <param name="requestPath">The address asked for, encoded, no query: the canonical one when the module names none.</param>
    /// <param name="baseUrl">The site's address (<c>https://host</c>), when known, to make JSON-LD addresses absolute.</param>
    public static string Render(string culture, ModulePage page, string section, string homeHref, string folder, string requestPath, string? baseUrl)
    {
        string Rel(string link) => folder + link;
        string Abs(string path) => baseUrl is null ? path : baseUrl.TrimEnd('/') + path;
        var canonical = page.Canonical is { } c ? Rel(c) : requestPath;
        var html = new StringBuilder("<!doctype html><html lang=\"").Append(E(culture)).Append("\" dir=\"").Append(SiteText.DirectionOf(culture))
            .Append("\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"><title>").Append(E(page.Title)).Append("</title>");
        if (page.Description is not null) html.Append("<meta name=\"description\" content=\"").Append(E(page.Description)).Append("\">");
        if (page.NoIndex) html.Append("<meta name=\"robots\" content=\"noindex\">");
        html.Append("<link rel=\"canonical\" href=\"").Append(E(Abs(canonical))).Append("\">");
        if (page.Previous is not null) html.Append("<link rel=\"prev\" href=\"").Append(E(Abs(Rel(page.Previous)))).Append("\">");
        if (page.Next is not null) html.Append("<link rel=\"next\" href=\"").Append(E(Abs(Rel(page.Next)))).Append("\">");
        foreach (var block in page.JsonLd) html.Append("<script type=\"application/ld+json\">").Append(block).Append("</script>");
        if (page.Breadcrumbs.Count > 0) html.Append("<script type=\"application/ld+json\">").Append(Breadcrumbs(culture, page, section, homeHref, folder, Abs)).Append("</script>");
        html.Append("<style>").Append(Css).Append("</style></head><body><main><nav><a href=\"").Append(E(homeHref)).Append("\">")
            .Append(E(SiteText.For(culture).Home)).Append("</a><a href=\"").Append(E(folder)).Append("\">").Append(E(section)).Append("</a></nav><h1>")
            .Append(E(page.Title)).Append("</h1>").Append(page.Html);
        if (page.Previous is not null || page.Next is not null)
        {
            html.Append("<p class=\"paging\">");
            if (page.Previous is not null) html.Append("<a rel=\"prev\" href=\"").Append(E(Rel(page.Previous))).Append("\">").Append(E(SiteText.For(culture).Previous)).Append("</a>");
            if (page.Next is not null) html.Append("<a rel=\"next\" href=\"").Append(E(Rel(page.Next))).Append("\">").Append(E(SiteText.For(culture).Next)).Append("</a>");
            html.Append("</p>");
        }
        return html.Append("</main></body></html>").ToString();
    }

    private static string Breadcrumbs(string culture, ModulePage page, string section, string homeHref, string folder, Func<string, string> abs)
    {
        var items = new System.Text.Json.Nodes.JsonArray();
        var position = 1;
        void Add(string name, string path) => items.Add(new System.Text.Json.Nodes.JsonObject
            { ["@type"] = "ListItem", ["position"] = position++, ["name"] = name, ["item"] = abs(path) });
        Add(SiteText.For(culture).Home, homeHref);
        Add(section, folder);
        foreach (var crumb in page.Breadcrumbs) Add(crumb.Name, folder + crumb.Path);
        return new System.Text.Json.Nodes.JsonObject { ["@context"] = "https://schema.org", ["@type"] = "BreadcrumbList", ["itemListElement"] = items }.ToJsonString();
    }
}
