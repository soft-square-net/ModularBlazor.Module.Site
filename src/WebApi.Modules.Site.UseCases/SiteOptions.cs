namespace soft.square.net.WebApi.Modules.Site.UseCases;

/// <summary>Module settings (section <c>Site</c>; defaults in the manifest, changed on the Host Modules page).</summary>
public sealed class SiteOptions
{
    /// <summary>
    /// The gateway's address, where this module calls Content and ContentDesigner (<c>{ApiBaseUrl}/api/content/public/...</c>),
    /// always anonymously and with the tenant in <c>X-Tenant</c>. Empty (the default): every public page answers 503.
    /// </summary>
    public string ApiBaseUrl { get; set; } = "";

    /// <summary>
    /// How long an answer of Content or ContentDesigner is reused, in seconds (0: never). Publication events retire the
    /// answers at once; this bounds how stale the site can be when an event is lost or none exists.
    /// </summary>
    public int CacheSeconds { get; set; } = 60;

    /// <summary>How often a replica re-reads the tenant's cache stamp, in seconds (0: on every request).</summary>
    public int StampCheckSeconds { get; set; } = 2;

    /// <summary>The memory the cache may use on one replica, in megabytes (all tenants together). Read at load.</summary>
    public int CacheSizeMegabytes { get; set; } = 64;

    /// <summary>
    /// <c>max-age</c> of a page for browsers and CDNs, in seconds. 0 (the default): they revalidate every time, so a
    /// taken-down post is not served from their copies.
    /// </summary>
    public int BrowserCacheSeconds { get; set; }

    /// <summary>
    /// The language of a post's own text when its script does not tell, and of error pages; and, for a tenant without
    /// Module.Seo's publication profile, the default language <c>/</c> goes to (when it is one of <see cref="Languages"/>).
    /// </summary>
    public string DefaultCulture { get; set; } = "en";

    /// <summary>
    /// The site's languages (subfolders) of a tenant whose Module.Seo publication profile names none, or that has no
    /// Module.Seo, separated by commas.
    /// </summary>
    public string Languages { get; set; } = "en,ar";

    /// <summary>The list display of the posts on the home, section and tag pages (<c>card</c>, <c>teaser</c>, <c>list-item</c>).</summary>
    public string ListDisplay { get; set; } = "card";

    /// <summary>
    /// The stylesheets of a page that lists posts, separated by commas: what draws the spacing, sizes and colors a list
    /// display asks for (<c>data-mb-*</c>), as on designed posts. Paths on the site's own host: the page's policy allows no
    /// other. Empty: none.
    /// </summary>
    public string ListStylesheets { get; set; } = DefaultListStylesheets;

    public const string DefaultListStylesheets =
        "/_content/soft.square.net.UI.MudTail/css/mudtail.min.css,/_content/soft.square.net.UI.MudTail/css/packs/editorial.min.css";

    /// <summary>
    /// Post pages, designed ones included, have the site's header, footer and dark colors, as its lists do. Off: a design stands
    /// as it was drawn, for a tenant whose designs hold their own.
    /// </summary>
    public bool PostFrame { get; set; } = true;

    /// <summary>
    /// The folder on the host's disk with each tenant's brand: <c>{BrandFolder}/{tenant id}/</c> holds <c>logo.svg</c>,
    /// <c>logo-dark.svg</c>, <c>favicon.svg</c>, <c>brand.css</c> (each optional) and the fonts and pictures the stylesheet
    /// names. A full path. Empty: the site's plain look.
    /// </summary>
    public string BrandFolder { get; set; } = "";

    /// <summary>Posts on one page of the home, section and tag pages (1 to 100).</summary>
    public int ListPageSize { get; set; } = 20;

    /// <summary>
    /// The site's address in <c>sitemap.xml</c> and <c>robots.txt</c>, e.g. <c>https://{tenant}.news.example</c>
    /// (<c>{tenant}</c> is the tenant id). Empty: the tenant host name the request came on, else the tenant's first host.
    /// </summary>
    public string PublicBaseUrl { get; set; } = "";

    /// <summary>
    /// The Readers service's address, e.g. <c>https://api.readers.example</c>. When set, the site's hosts answer
    /// <c>/.well-known/assetlinks.json</c> and <c>/.well-known/apple-app-site-association</c> from it (its
    /// <c>Readers:Apps:{tenant}</c>), so the site's links open in its apps. Empty (the default): both answer 404.
    /// </summary>
    public string ReadersApiUrl { get; set; } = "";

    /// <summary>How long one call to Content or ContentDesigner may take, in seconds. Read at load.</summary>
    public int RequestTimeoutSeconds { get; set; } = 10;

    /// <summary>Reader formats (<c>Site:Formats:*</c>): the defaults of a tenant Module.Readers sent nothing for, and the beacon.</summary>
    public Formats.FormatOptions Formats { get; set; } = new();

    /// <summary>Display ads on post pages (<c>Site:Ads:*</c>), from the tenant's Ads Server.</summary>
    public Ads.AdsOptions Ads { get; set; } = new();

    /// <summary>The tenant's widgets on the home, section, tag and post pages (<c>Site:Widgets:*</c>), from its Widgets module.</summary>
    public Widgets.WidgetsOptions Widgets { get; set; } = new();

    /// <summary>The layout of the home, section and tag pages (<c>Site:Templates:*</c>), from the tenant's SiteTemplates module.</summary>
    public Templates.TemplatesOptions Templates { get; set; } = new();

    /// <summary>The tournament pages (<c>Site:Tournaments:*</c>), from the tenant's Tournament module (off by default).</summary>
    public Tournaments.TournamentsOptions Tournaments { get; set; } = new();

    /// <summary>
    /// Pages any module serves on the public site (<c>Site:ModulePages:{key}:*</c>): a prefix and the module's pages endpoint
    /// (see <see cref="ModulePages.ModulePagesOptions"/>). Empty by default.
    /// </summary>
    public Dictionary<string, ModulePages.ModulePagesOptions> ModulePages { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The newsletter sign-up pages and their calls to the Audience service (off by default).</summary>
    public Audience.AudienceOptions Audience { get; set; } = new();
}
