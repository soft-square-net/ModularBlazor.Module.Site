using soft.square.net.WebApi.Modules.Site.UseCases.Pages;

namespace soft.square.net.WebApi.Modules.Site.UseCases.Seo;

/// <summary>Whether the tenant's Module.Seo answered.</summary>
public enum SeoState
{
    /// <summary>Module.Seo is not active for the tenant: Site's plain sitemap and <c>robots.txt</c>, no redirects.</summary>
    Absent,
    /// <summary>Module.Seo answered (now, or recently: its last answer is used while it fails).</summary>
    Active,
    /// <summary>Module.Seo failed and nothing of it is known yet: pages use the defaults, crawl files answer 503.</summary>
    Unavailable
}

/// <summary>
/// What the site follows for the current tenant: Module.Seo's <c>settings.json</c> where it has one, else Site's own
/// settings and the host's indexable flag.
/// </summary>
/// <param name="Version">Module.Seo's policy version (0 without it): part of the keys of the redirects and head values.</param>
/// <param name="Indexable">Search engines may index the site: the host's flag, and Module.Seo's.</param>
/// <param name="Amp">Posts have AMP pages; off without Module.Seo, as in Content.</param>
/// <param name="PrimaryHost">The host canonical addresses use; null when Module.Seo names none (no host redirects).</param>
/// <param name="Hosts">Each language's host (lower-case tags).</param>
/// <param name="Languages">The site's languages, each a subfolder (lower-case tags), the default first.</param>
/// <param name="TagPrefix">Where tag pages are, <c>/tags</c>; null: none.</param>
public sealed record SiteSettings(SeoState Seo, int Version, bool Indexable, bool Amp, string? PrimaryHost,
    IReadOnlyDictionary<string, string> Hosts, IReadOnlyList<string> Languages, string? TagPrefix, bool LlmsTxt)
{
    /// <summary>Where <c>/</c> goes: the first language (the publication profile's order, else Site's default).</summary>
    public string DefaultLanguage => Languages[0];

    /// <summary>The site language a path segment names (ignoring case), or null.</summary>
    public string? LanguageOf(string? segment) =>
        segment is null ? null : Languages.FirstOrDefault(l => string.Equals(l, segment, StringComparison.OrdinalIgnoreCase));

    /// <summary>The host of a language's pages: its own, else the primary host; null when none is set.</summary>
    public string? HostOf(string? language) =>
        language is not null && Hosts.TryGetValue(language, out var host) ? host : PrimaryHost;

    /// <summary>Whether a host is one the site's pages are served on (a language's or the primary).</summary>
    public bool IsSiteHost(string host) =>
        string.Equals(host, PrimaryHost, StringComparison.OrdinalIgnoreCase)
        || Hosts.Values.Any(h => string.Equals(h, host, StringComparison.OrdinalIgnoreCase));

    /// <summary>The tag prefix's segments (<c>["tags"]</c>); empty without tag pages.</summary>
    public IReadOnlyList<string> TagSegments => TagPrefix is null ? [] : TagPrefix.Trim('/').Split('/');

    /// <summary>The settings of a tenant without Module.Seo (or before it ever answered).</summary>
    public static SiteSettings Plain(SeoState state, bool indexable, IReadOnlyList<string> languages) =>
        new(state, 0, indexable, Amp: false, PrimaryHost: null, new Dictionary<string, string>(), languages, DefaultTagPrefix, LlmsTxt: false);

    /// <summary>Module.Seo's starter tag prefix, used without it.</summary>
    public const string DefaultTagPrefix = "/tags";

    /// <summary>
    /// The effective settings: Module.Seo's when it answered (its languages, else <paramref name="siteLanguages"/>), the
    /// indexable flag only when both the host and Module.Seo allow it.
    /// </summary>
    public static SiteSettings Of(SeoState state, SeoSettings? seo, bool hostIndexable, IReadOnlyList<string> siteLanguages)
    {
        if (seo is null) return Plain(state, hostIndexable, siteLanguages);
        var languages = seo.Languages.Where(SiteAddress.IsCulture).Select(l => l.ToLowerInvariant()).Distinct().ToList();
        var hosts = seo.Hosts.Where(h => SiteAddress.IsCulture(h.Key) && IsHost(h.Value))
            .GroupBy(h => h.Key.ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First().Value.ToLowerInvariant());
        var primary = IsHost(seo.PrimaryHost) ? seo.PrimaryHost!.ToLowerInvariant() : null;
        return new SiteSettings(state, seo.Version, hostIndexable && seo.Indexable, seo.Amp, primary, hosts,
            languages.Count > 0 ? languages : siteLanguages, ValidPrefix(seo.TagPrefix), seo.LlmsTxt);
    }

    /// <summary>The languages of <see cref="SiteOptions.Languages"/>, the default culture first when it is one of them.</summary>
    public static IReadOnlyList<string> LanguagesOf(SiteOptions options)
    {
        var languages = options.Languages.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(SiteAddress.IsCulture).Select(l => l.ToLowerInvariant()).Distinct().ToList();
        if (languages.Count == 0) languages.Add(SiteAddress.IsCulture(options.DefaultCulture) ? options.DefaultCulture.ToLowerInvariant() : "en");
        var preferred = options.DefaultCulture?.ToLowerInvariant();
        if (preferred is not null && languages.Remove(preferred)) languages.Insert(0, preferred);
        return languages;
    }

    private static string? ValidPrefix(string? prefix)
    {
        if (string.IsNullOrWhiteSpace(prefix)) return null;
        var trimmed = "/" + prefix.Trim().Trim('/');
        return trimmed.Length > 1 && SiteAddress.IsSitePath(trimmed) ? trimmed : null;
    }

    /// <summary>A host name, with a port when it has one; never a path, user or scheme.</summary>
    private static bool IsHost(string? host) =>
        host is { Length: > 0 and <= 253 } && Uri.CheckHostName(host.Split(':')[0]) != UriHostNameType.Unknown
        && host.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or ':');
}
