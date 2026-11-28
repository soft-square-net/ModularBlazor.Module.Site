using System.Globalization;
using System.Security;
using System.Text;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;

namespace soft.square.net.WebApi.Modules.Site.UseCases.Pages;

/// <summary>
/// <c>sitemap.xml</c> (<see href="https://www.sitemaps.org/protocol.html"/>). One file holds at most
/// <see cref="PostsPerFile"/> posts; with more, <c>sitemap.xml</c> is an index of <c>sitemap-{n}.xml</c>. A post has an
/// address per language, at most 21, so a file stays far under the protocol's 50,000 addresses and 50 MB.
/// </summary>
public static class Sitemaps
{
    /// <summary>Also the largest page of Content's list: one file is one call.</summary>
    public const int PostsPerFile = 500;

    /// <summary>The protocol's limit of files in an index.</summary>
    public const int MaxFiles = 50_000;

    public static int FileCount(int posts) => Math.Clamp((int)Math.Ceiling(posts / (double)PostsPerFile), 1, MaxFiles);

    public static string Index(string baseUrl, int files)
    {
        var xml = Start("sitemapindex", "");
        for (var n = 1; n <= files; n++)
            xml.Append("<sitemap><loc>").Append(Escape($"{baseUrl}/sitemap-{n.ToString(CultureInfo.InvariantCulture)}.xml"))
                .Append("</loc></sitemap>\n");
        return xml.Append("</sitemapindex>\n").ToString();
    }

    public static string Urls(string baseUrl, IReadOnlyList<SiteListItem> posts)
    {
        var xml = Start("urlset", " xmlns:xhtml=\"http://www.w3.org/1999/xhtml\"");
        foreach (var post in posts)
        {
            var addresses = post.Addresses.Where(a => SiteAddress.IsSitePath(a.Path)).ToList();
            // The same page in other languages (hreflang), when the languages have addresses of their own.
            var languages = addresses.Where(a => SiteAddress.IsCulture(a.Culture)).ToList();
            var alternates = languages.Select(a => a.Path).Distinct(StringComparer.Ordinal).Count() > 1 ? languages : [];
            foreach (var path in addresses.Select(a => a.Path).Distinct(StringComparer.Ordinal))
            {
                xml.Append("<url><loc>").Append(Escape(baseUrl + SiteAddress.Encode(path))).Append("</loc><lastmod>")
                    .Append(post.UpdatedAt.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)).Append("</lastmod>");
                if (alternates.Any(a => a.Path == path))
                    foreach (var other in alternates)
                        xml.Append("<xhtml:link rel=\"alternate\" hreflang=\"").Append(Escape(other.Culture!))
                            .Append("\" href=\"").Append(Escape(baseUrl + SiteAddress.Encode(other.Path))).Append("\"/>");
                xml.Append("</url>\n");
            }
        }
        return xml.Append("</urlset>\n").ToString();
    }

    private static StringBuilder Start(string element, string namespaces) =>
        new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<").Append(element)
            .Append(" xmlns=\"http://www.sitemaps.org/schemas/sitemap/0.9\"").Append(namespaces).Append(">\n");

    private static string Escape(string value) => SecurityElement.Escape(value);
}
