using System.Net;
using System.Text;
using soft.square.net.WebApi.Modules.Site.UseCases.Pages;

namespace soft.square.net.WebApi.Modules.Site.UseCases.Brand;

/// <summary>The tenant's brand: the files of its folder in <see cref="SiteOptions.BrandFolder"/>.</summary>
public interface ISiteBrand
{
    /// <summary>What the tenant's pages show; null when it has no brand.</summary>
    SiteBrand? Current();

    /// <summary>The full path of one of the tenant's brand files; null when there is none, or it is no kind of file a brand has.</summary>
    string? FileAt(string name);
}

/// <summary>A newspaper's own look, on every page that has the site's header. Each value is an address on the site's host; null: none.</summary>
/// <param name="Logo">Shown before the site's name in the header.</param>
/// <param name="DarkLogo">The logo for the footer, which is always dark; null: <paramref name="Logo"/>.</param>
/// <param name="Icon">The browser tab's icon.</param>
/// <param name="Stylesheet">Loaded after the page's own styles, so it wins.</param>
public sealed record SiteBrand(string? Logo, string? DarkLogo, string? Icon, string? Stylesheet)
{
    /// <summary>The folder of the brand's files on the site's host.</summary>
    public const string Folder = "_brand";

    private const string LogoStyle = "<style class=\"site-frame\">.site-name:has(.site-logo){display:inline-flex;align-items:center;gap:.625rem}"
        + ".site-logo{block-size:2.25rem;inline-size:auto;flex:none}</style>";

    /// <summary>The page with the brand's icon and stylesheet, and a policy that lets it load them.</summary>
    public SiteResponse Apply(SiteResponse page)
    {
        if (page.ContentType != SiteResponse.Html) return page;
        var links = new StringBuilder();
        if (Icon is not null) links.Append("<link rel=\"icon\" href=\"").Append(WebUtility.HtmlEncode(Icon)).Append("\">");
        if (Logo is not null) links.Append(LogoStyle);
        // The class tells the formats' script to keep it when it changes the page's styles.
        if (Stylesheet is not null)
            links.Append("<link rel=\"stylesheet\" class=\"site-frame\" href=\"").Append(WebUtility.HtmlEncode(Stylesheet)).Append("\">");
        return page with
        {
            Body = PageInjection.InHead(page.Body, links.ToString()),
            ContentSecurityPolicy = page.ContentSecurityPolicy is { } csp ? AllowOwnFiles(csp) : null
        };
    }

    /// <summary>The policy with the site's own host allowed for styles, pictures and fonts.</summary>
    public static string AllowOwnFiles(string csp)
    {
        var directives = csp.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        foreach (var name in (string[])["style-src", "img-src", "font-src"])
        {
            var at = directives.FindIndex(d => d.Split(' ')[0] == name);
            if (at < 0) directives.Add(name + " 'self'");
            else if (directives[at] == name + " 'none'") directives[at] = name + " 'self'";
            else if (!directives[at].Split(' ').Contains("'self'")) directives[at] = name + " 'self'" + directives[at][name.Length..];
        }
        return string.Join("; ", directives);
    }
}
