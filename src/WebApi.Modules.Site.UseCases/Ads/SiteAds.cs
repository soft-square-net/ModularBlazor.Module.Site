using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Site.UseCases.Caching;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;

namespace soft.square.net.WebApi.Modules.Site.UseCases.Ads;

/// <summary>
/// What each tenant's Ads Server last answered (each page's config and <c>ads.txt</c>), and until when not to ask it again
/// after a failure (a module singleton). At most <see cref="MaxPages"/> page answers are kept per replica.
/// </summary>
public sealed class AdsMemory
{
    /// <summary>How long the Ads Server is not asked again after a failure.</summary>
    public static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(10);

    public const int MaxPages = 10_000;

    private readonly ConcurrentDictionary<string, AdsPage?> _pages = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, AdsFile?> _files = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _failedUntil = new(StringComparer.Ordinal);

    public void Keep(string tenant, string page, AdsPage? answer)
    {
        if (_pages.Count >= MaxPages) _pages.Clear();
        _pages[tenant + "\n" + page] = answer;
        _failedUntil.TryRemove(tenant, out _);
    }

    public (bool Known, AdsPage? Page) Last(string tenant, string page) =>
        _pages.TryGetValue(tenant + "\n" + page, out var answer) ? (true, answer) : (false, null);

    public void KeepFile(string tenant, AdsFile? file)
    {
        _files[tenant] = file;
        _failedUntil.TryRemove(tenant, out _);
    }

    public (bool Known, AdsFile? File) LastFile(string tenant) =>
        _files.TryGetValue(tenant, out var file) ? (true, file) : (false, null);

    public void Failed(string tenant, DateTimeOffset until) => _failedUntil[tenant] = until;

    public bool IsFailing(string tenant, DateTimeOffset now) => _failedUntil.TryGetValue(tenant, out var until) && until > now;
}

/// <summary>The ads of a page as the site shows them: the Ads Server's state and, when the page has ads, its config.</summary>
public sealed record AdsAnswer(AdsState State, AdsPage? Page)
{
    public static readonly AdsAnswer Absent = new(AdsState.Absent, null);
    public static readonly AdsAnswer Unavailable = new(AdsState.Unavailable, null);
}

/// <summary>
/// The Ads Server's answers as the site uses them, from Site's cache (scoped). <b>Fail open:</b> when the Ads Server is
/// absent, or fails and has no last answer, the page has no ads and is served as without them; a failure never fails a page.
/// After a failure the last answer is used and the Ads Server is asked again after <see cref="AdsMemory.RetryAfter"/>.
/// </summary>
public sealed class SiteAds(IAdsSource ads, SiteCache cache, ITenantContext tenant, IOptionsMonitor<SiteOptions> options,
    AdsMemory memory, TimeProvider clock, ILogger<SiteAds> log)
{
    private const char Sep = (char)10;

    /// <summary>The ads of a post's page: <see cref="AdsAnswer.Page"/> is set only when the page has ads.</summary>
    public async Task<AdsAnswer> PageAsync(AdsPageQuery query, CancellationToken ct)
    {
        if (!options.CurrentValue.Ads.Enabled) return AdsAnswer.Absent;
        var tenantId = tenant.Required.Id;
        // The values come from the post (its public id, term and language), checked before this: no control characters.
        // The post's tags are part of it (an edit changes the contextual signals), and so are the slots the design placed:
        // the markers' values were checked before they got here, so none holds the separator.
        var key = $"{query.PublicId}{Sep}{query.Section}{Sep}{query.Language}{Sep}{string.Join(Sep, query.Tags)}"
                  + (query.Placed is { Count: > 0 } placed ? $"{Sep}placed={string.Join(',', placed)}" : "");
        var now = clock.GetUtcNow();
        if (!memory.IsFailing(tenantId, now))
        {
            try
            {
                var answer = cache.Enabled
                    ? await cache.GetAsync($"{tenantId}{Sep}ads{Sep}page{Sep}{key}", p => p?.Config.Length ?? 0,
                        () => ads.GetPageAsync(query, CancellationToken.None), ct)
                    : await ads.GetPageAsync(query, ct);
                memory.Keep(tenantId, key, answer);
                return Of(answer);
            }
            catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                log.LogWarning(e, "The Ads Server could not answer for post {PublicId} of tenant {Tenant}; its last answer is used, or no ads",
                    query.PublicId, tenantId);
                memory.Failed(tenantId, now + AdsMemory.RetryAfter);
            }
        }
        var (known, last) = memory.Last(tenantId, key);
        return known ? Of(last) : AdsAnswer.Unavailable;
    }

    /// <summary>
    /// The site's <c>ads.txt</c> as the Ads Server answers it (its 200 and 404 are kept); null without the Ads Server. When it
    /// fails, its last answer; with none, throws <see cref="SiteSourceException"/> (503: crawlers keep the file they have).
    /// </summary>
    public async Task<AdsFile?> AdsTxtAsync(CancellationToken ct)
    {
        var tenantId = tenant.Required.Id;
        var now = clock.GetUtcNow();
        if (!memory.IsFailing(tenantId, now))
        {
            try
            {
                var file = cache.Enabled
                    ? await cache.GetAsync($"{tenantId}{Sep}ads{Sep}ads.txt", f => f?.Body.Length ?? 0,
                        () => ads.GetAdsTxtAsync(CancellationToken.None), ct, f => f is null || f.Status is 200 or 404)
                    : await ads.GetAdsTxtAsync(ct);
                if (file is null || file.Status is 200 or 404)
                {
                    memory.KeepFile(tenantId, file);
                    return file;
                }
                log.LogWarning("The Ads Server answered {Status} for ads.txt of tenant {Tenant}", file.Status, tenantId);
            }
            catch (SiteSourceException e)
            {
                log.LogWarning(e, "The Ads Server could not answer ads.txt of tenant {Tenant}", tenantId);
                memory.Failed(tenantId, now + AdsMemory.RetryAfter);
            }
        }
        var (known, last) = memory.LastFile(tenantId);
        return known ? last : throw new SiteSourceException("The Ads Server could not be asked for ads.txt.");
    }

    private static AdsAnswer Of(AdsPage? page) =>
        page is null ? AdsAnswer.Absent : new AdsAnswer(AdsState.Active, page.Enabled && page.Slots.Count > 0 ? page : null);
}
