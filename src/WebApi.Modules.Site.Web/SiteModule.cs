using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using soft.square.net.WebApi.Contracts;
using soft.square.net.WebApi.Modules.Site.UseCases.Events;
using soft.square.net.WebApi.Modules.Site.Web.Configurations;

namespace soft.square.net.WebApi.Modules.Site.Web;

/// <summary>
/// The module: its manifest and its services. This is the composition root: the runtime creates it, reads the manifest
/// and calls <see cref="ConfigureServices"/> on the module's own container; the endpoints are in
/// <see cref="SiteRoutes"/>, mapped under <c>/api/site</c>. It has no permissions: everything it serves is public.
/// </summary>
public sealed class SiteModule : IRuntimeModule
{
    public ModuleManifest Manifest { get; } = new("site", "Site", "0.1.0", "site")
    {
        Description = "Site: the public, server-rendered site: a subfolder per language, the home, section and tag pages, published posts and their AMP pages, redirects and the primary host, the crawl files (forwarded to Module.Seo, or a plain sitemap.xml and robots.txt), and the reader's choice of a post's format.",
        // ApiBaseUrl is the gateway, for Content and ContentDesigner. Empty: the pages answer 503 until it is set.
        DefaultSettings = new Dictionary<string, string?>
        {
            ["Site:ApiBaseUrl"] = "",
            ["Site:CacheSeconds"] = "60",
            ["Site:StampCheckSeconds"] = "2",
            ["Site:CacheSizeMegabytes"] = "64",
            ["Site:BrowserCacheSeconds"] = "0",
            ["Site:DefaultCulture"] = "en",
            // The languages (subfolders) of a tenant whose Module.Seo profile names none, and the home, section and tag
            // pages' list display and page size.
            ["Site:Languages"] = "en,ar",
            ["Site:ListDisplay"] = "card",
            // What draws the spacing, sizes and colors of the posts' list display (empty: none).
            ["Site:ListStylesheets"] = SiteOptions.DefaultListStylesheets,
            // The site's header, footer and dark colors on post pages too.
            ["Site:PostFrame"] = "true",
            // The folder with each tenant's logo, icon, stylesheet and fonts, {folder}/{tenant id}/ (empty: the plain look).
            ["Site:BrandFolder"] = "",
            ["Site:ListPageSize"] = "20",
            ["Site:PublicBaseUrl"] = "",
            ["Site:RequestTimeoutSeconds"] = "10",
            // Reader formats of a tenant Module.Readers sent none for (off, contextual, personalized, measure), and
            // Readers' beacon address (empty: nothing is ever sent).
            ["Site:Formats:Consent"] = "contextual",
            ["Site:Formats:Exploration"] = "10",
            ["Site:Formats:Allowed"] = "full,full-visual,full-skim,full-long-read,full-listen",
            ["Site:Formats:BeaconUrl"] = "",
            // Widgets of the home, section, tag and post pages, from the tenant's Widgets module (false: none).
            ["Site:Widgets:Enabled"] = "true",
            // The layout of the home, section and tag pages, from the tenant's SiteTemplates module (false: the built-in one).
            ["Site:Templates:Enabled"] = "true"
        },
        // Integration event patterns this module handles: the host binds the module's queue to them at install.
        Subscriptions = SiteSubscriptions.All
    };

    public void ConfigureServices(IServiceCollection services, IConfiguration settings) => services.AddServiceConfigs(settings);
}
