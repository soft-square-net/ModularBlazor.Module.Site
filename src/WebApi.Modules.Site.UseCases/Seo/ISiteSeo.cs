namespace soft.square.net.WebApi.Modules.Site.UseCases.Seo;

/// <summary>
/// Module.Seo's public answers for the site (<c>/api/seo/site/…</c>, anonymous, the tenant in <c>X-Tenant</c>): its
/// settings, the manual redirects, the head values of the home, section and tag pages, and the crawl files Site forwards.
/// Every method throws <see cref="Sources.SiteSourceException"/> when Module.Seo cannot answer; "Module.Seo is not active
/// for the tenant" (nothing mapped at the route) is an answer: null.
/// </summary>
public interface ISiteSeo
{
    /// <summary><c>GET settings.json</c>; null when Module.Seo is not active.</summary>
    Task<SeoSettings?> GetSettingsAsync(CancellationToken ct);

    /// <summary><c>GET redirects.json</c>; empty when Module.Seo is not active.</summary>
    Task<IReadOnlyList<SeoRedirect>> GetRedirectsAsync(CancellationToken ct);

    /// <summary><c>GET head.json</c>; null when Module.Seo is not active or does not know the page.</summary>
    Task<SeoHead?> GetHeadAsync(SeoHeadQuery query, CancellationToken ct);

    /// <summary>
    /// <c>GET profile.json?language=</c>: the publication's name, logo and profiles in a language, for the <c>publisher</c> of
    /// the JSON-LD; null when Module.Seo is not active, or (an older Module.Seo) has no such answer.
    /// </summary>
    Task<SeoProfile?> GetProfileAsync(string language, CancellationToken ct) => Task.FromResult<SeoProfile?>(null);

    /// <summary>
    /// <c>GET {path}</c> (a crawl file: <c>robots.txt</c>, a sitemap, a feed…) as Module.Seo answers it: 200, its own 404 or
    /// 503. Null when Module.Seo is not active.
    /// </summary>
    Task<SeoFile?> GetFileAsync(string path, CancellationToken ct);
}

/// <summary>Module.Seo's <c>settings.json</c> (docs/site.md in Module.Seo).</summary>
/// <param name="Version">The policy version: when it changes, the redirects and head values are read again.</param>
/// <param name="Hosts">The host of each profile language: its own, else <paramref name="PrimaryHost"/>.</param>
/// <param name="TagPrefix">Where tag pages are (<c>/tags</c>: <c>/{language}/tags/{slug}</c>); null: no tag pages.</param>
public sealed record SeoSettings(int Version, bool Indexable, bool Amp, string? PrimaryHost, IReadOnlyDictionary<string, string> Hosts,
    IReadOnlyList<string> Languages, string? TagPrefix, int ThinTagThreshold, bool LlmsTxt);

/// <summary>A manual redirect: <paramref name="From"/> a decoded path (with a query when it matches only that one).</summary>
/// <param name="To">A path on the site or an http(s) address; null for 410.</param>
/// <param name="Status">301, 302 or 410.</param>
public sealed record SeoRedirect(string From, string? To, int Status);

/// <summary>What <c>head.json</c> is asked: the page (<c>home</c>, <c>section</c>, <c>tag</c>), its language and number.</summary>
public sealed record SeoHeadQuery(string Page, string Language, int PageNumber, string? Name = null, string? Description = null,
    string? Concept = null)
{
    public const string Home = "home";
    public const string Section = "section";
    public const string Tag = "tag";
}

/// <summary>A site page's title, description and <c>noindex</c> (with its reason: <c>environment</c> or <c>thin</c>).</summary>
public sealed record SeoHead(string Title, string? Description, bool NoIndex, string? NoIndexReason = null);

/// <summary>A crawl file as Module.Seo answered it.</summary>
public sealed record SeoFile(int Status, string? ContentType, string Body, string? CacheControl);

/// <summary>An image of the publication profile: its address (as Module.Seo keeps it) and, when known, its size.</summary>
public sealed record SeoImage(string Url, int? Width = null, int? Height = null);

/// <summary>The publication in one language (Module.Seo's <c>profile.json</c>): every part is optional.</summary>
public sealed record SeoProfile(string? Name = null, string? AlternateName = null, SeoImage? Logo = null, IReadOnlyList<string>? SameAs = null);
