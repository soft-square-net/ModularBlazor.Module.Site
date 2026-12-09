using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Indexing;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Site.UseCases.Caching;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;

namespace soft.square.net.WebApi.Modules.Site.UseCases.Seo;

/// <summary>
/// What each tenant's Module.Seo last answered for its settings, and until when not to ask it again after a failure (a
/// module singleton).
/// </summary>
public sealed class SeoMemory
{
    /// <summary>How long Module.Seo is not asked again after a failure.</summary>
    public static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(10);

    private readonly ConcurrentDictionary<string, SeoSettings?> _last = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _failedUntil = new(StringComparer.Ordinal);

    public void Keep(string tenant, SeoSettings? settings)
    {
        _last[tenant] = settings;
        _failedUntil.TryRemove(tenant, out _);
    }

    /// <summary>The last answer: Known is false when Module.Seo never answered on this replica.</summary>
    public (bool Known, SeoSettings? Settings) Last(string tenant) =>
        _last.TryGetValue(tenant, out var settings) ? (true, settings) : (false, null);

    public void Failed(string tenant, DateTimeOffset until) => _failedUntil[tenant] = until;

    public bool IsFailing(string tenant, DateTimeOffset now) => _failedUntil.TryGetValue(tenant, out var until) && until > now;
}

/// <summary>
/// Module.Seo's answers as the site uses them, from Site's cache (scoped). The settings are read again every
/// <see cref="SiteOptions.CacheSeconds"/>; the redirects and the head values carry the settings' version in their keys,
/// so a new policy version drops them. Head values and crawl files also carry the tenant's cache stamp (a publication
/// changes thin tags and sitemaps).
/// <para>When Module.Seo fails, its last answer is used, and it is asked again after <see cref="SeoMemory.RetryAfter"/>;
/// with none, the pages use Site's own settings and the crawl files answer 503.</para>
/// </summary>
public sealed class SiteSeoReader(ISiteSeo seo, SiteCache cache, ICacheStamps stamps, ITenantContext tenant,
    IOptionsMonitor<SiteOptions> options, IServiceProvider services, SeoMemory memory, TimeProvider clock,
    ILogger<SiteSeoReader> log)
{
    private const char Sep = (char)10;

    private SiteSettings? _settings;

    /// <summary>The host's indexable flag. A host without it (an older platform) counts as not indexable, as in Module.Seo.</summary>
    private bool HostIndexable => services.GetService<IEnvironmentIndexing>()?.Indexable ?? false;

    /// <summary>The tenant's effective settings (read once per request).</summary>
    public async Task<SiteSettings> SettingsAsync(CancellationToken ct)
    {
        if (_settings is not null) return _settings;
        var tenantId = tenant.Required.Id;
        var languages = SiteSettings.LanguagesOf(options.CurrentValue);
        var now = clock.GetUtcNow();
        if (!memory.IsFailing(tenantId, now))
        {
            try
            {
                var answer = cache.Enabled
                    ? await cache.GetAsync($"{tenantId}\nseo\nsettings", _ => 1000, () => seo.GetSettingsAsync(CancellationToken.None), ct)
                    : await seo.GetSettingsAsync(ct);
                memory.Keep(tenantId, answer);
                return _settings = SiteSettings.Of(answer is null ? SeoState.Absent : SeoState.Active, answer, HostIndexable, languages);
            }
            catch (SiteSourceException e)
            {
                log.LogWarning(e, "Module.Seo's site settings of tenant {Tenant} could not be read; its last ones are used", tenantId);
                memory.Failed(tenantId, now + SeoMemory.RetryAfter);
            }
        }
        var (known, last) = memory.Last(tenantId);
        return _settings = known
            ? SiteSettings.Of(last is null ? SeoState.Absent : SeoState.Active, last, HostIndexable, languages)
            : SiteSettings.Plain(SeoState.Unavailable, HostIndexable, languages);
    }

    /// <summary>The manual redirects; none without Module.Seo, or (logged, not kept) when they cannot be read.</summary>
    public async Task<RedirectTable> RedirectsAsync(SiteSettings settings, CancellationToken ct)
    {
        if (settings.Seo != SeoState.Active) return RedirectTable.Empty;
        try
        {
            return await CachedAsync($"redirects\n{settings.Version}", stamped: false, t => t.Size,
                async () => new RedirectTable(await seo.GetRedirectsAsync(CancellationToken.None)), ct);
        }
        catch (SiteSourceException e)
        {
            log.LogWarning(e, "Module.Seo's redirects of tenant {Tenant} could not be read", tenant.Required.Id);
            return RedirectTable.Empty;
        }
    }

    /// <summary>A site page's head values; null without Module.Seo, or (logged) when it cannot answer: Site writes its own.</summary>
    public async Task<SeoHead?> HeadAsync(SiteSettings settings, SeoHeadQuery query, CancellationToken ct)
    {
        if (settings.Seo != SeoState.Active) return null;
        try
        {
            return await CachedAsync($"head\n{settings.Version}\n{JsonSerializer.Serialize(query)}", stamped: true,
                h => h is null ? 0 : h.Title.Length + (h.Description?.Length ?? 0),
                () => seo.GetHeadAsync(query, CancellationToken.None), ct);
        }
        catch (SiteSourceException e)
        {
            log.LogWarning(e, "Module.Seo's head of a {Page} page of tenant {Tenant} could not be read", query.Page, tenant.Required.Id);
            return null;
        }
    }

    /// <summary>
    /// The publication's profile in a language (name, logo, profiles), for the JSON-LD's publisher; null without Module.Seo,
    /// or (logged) when it cannot answer: the page then writes the publisher it has.
    /// </summary>
    public async Task<SeoProfile?> ProfileAsync(SiteSettings settings, string language, CancellationToken ct)
    {
        if (settings.Seo != SeoState.Active) return null;
        try
        {
            return await CachedAsync($"profile{Sep}{settings.Version}{Sep}{language}", stamped: false,
                p => p is null ? 0 : (p.Name?.Length ?? 0) + (p.Logo?.Url.Length ?? 0) + 64,
                () => seo.GetProfileAsync(language, CancellationToken.None), ct);
        }
        catch (SiteSourceException e)
        {
            log.LogWarning(e, "Module.Seo's profile in {Language} of tenant {Tenant} could not be read", language, tenant.Required.Id);
            return null;
        }
    }

    /// <summary>A crawl file as Module.Seo answers it (its 200 and 404 are kept, a 503 is not); null without Module.Seo.</summary>
    public Task<SeoFile?> FileAsync(SiteSettings settings, string path, CancellationToken ct) =>
        CachedAsync($"file\n{settings.Version}\n{path}", stamped: true, f => f?.Body.Length ?? 0,
            () => seo.GetFileAsync(path, CancellationToken.None), ct, f => f is null || f.Status is 200 or 404);

    private async Task<T> CachedAsync<T>(string id, bool stamped, Func<T, int> size, Func<Task<T>> read, CancellationToken ct,
        Func<T, bool>? keep = null)
    {
        var tenantId = tenant.Required.Id;
        if (!cache.Enabled) return await read();
        var stamp = Guid.Empty;
        if (stamped)
        {
            if (await cache.StampAsync(tenantId, stamps, ct) is not { } current) return await read();
            stamp = current;
        }
        // The path and query come from a request, checked before this (no control characters).
        return await cache.GetAsync($"{tenantId}\n{stamp:n}\nseo\n{id}", size, read, ct, keep);
    }
}
