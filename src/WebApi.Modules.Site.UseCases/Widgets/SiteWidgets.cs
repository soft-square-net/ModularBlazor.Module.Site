using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Site.UseCases.Caching;

namespace soft.square.net.WebApi.Modules.Site.UseCases.Widgets;

/// <summary>
/// What each tenant's Widgets module last answered for each page, and until when not to ask it again after a failure
/// (a module singleton). At most <see cref="MaxPages"/> answers are kept per replica.
/// </summary>
public sealed class WidgetsMemory
{
    /// <summary>How long the Widgets module is not asked again after a failure.</summary>
    public static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(10);

    public const int MaxPages = 10_000;

    private readonly ConcurrentDictionary<string, WidgetsPage?> _pages = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _failedUntil = new(StringComparer.Ordinal);

    public void Keep(string tenant, string page, WidgetsPage? answer)
    {
        if (_pages.Count >= MaxPages) _pages.Clear();
        _pages[tenant + "\n" + page] = answer;
        _failedUntil.TryRemove(tenant, out _);
    }

    public (bool Known, WidgetsPage? Page) Last(string tenant, string page) =>
        _pages.TryGetValue(tenant + "\n" + page, out var answer) ? (true, answer) : (false, null);

    public void Failed(string tenant, DateTimeOffset until) => _failedUntil[tenant] = until;

    public bool IsFailing(string tenant, DateTimeOffset now) => _failedUntil.TryGetValue(tenant, out var until) && until > now;
}

/// <summary>
/// The Widgets module's answers as the site uses them, from Site's cache (scoped). <b>Fail open:</b> when the module is
/// absent, or fails and has no last answer, the page has no widgets and is served as without them; a failure never fails a
/// page. After a failure the last answer is used and the module is asked again after <see cref="WidgetsMemory.RetryAfter"/>.
/// </summary>
public sealed class SiteWidgets(IWidgetsSource widgets, SiteCache cache, ICacheStamps stamps, ITenantContext tenant, IOptionsMonitor<SiteOptions> options,
    WidgetsMemory memory, TimeProvider clock, ILogger<SiteWidgets> log)
{
    private const char Sep = (char)10;

    /// <summary>The widgets of a page; null when it has none (or the module is off, absent or failing).</summary>
    public async Task<WidgetsPage?> PageAsync(WidgetsQuery query, CancellationToken ct)
    {
        if (!options.CurrentValue.Widgets.Enabled) return null;
        var tenantId = tenant.Required.Id;
        // The values come from the page (its kind, language, the post's public id and term), checked before this.
        var key = $"{query.Kind}{Sep}{query.Language}{Sep}{query.PublicId}{Sep}{query.Section}";
        var now = clock.GetUtcNow();
        if (!memory.IsFailing(tenantId, now))
        {
            try
            {
                // Under the tenant's stamp, which widgets.changed.v1 renews: a saved change shows at once, not when the entry expires.
                var answer = cache.Enabled && await cache.StampAsync(tenantId, stamps, ct) is { } stamp
                    ? await cache.GetAsync($"{tenantId}{Sep}{stamp:n}{Sep}widgets{Sep}{key}", p => p?.Areas.Sum(a => a.Value.Length) ?? 0,
                        () => widgets.GetPageAsync(query, CancellationToken.None), ct)
                    : await widgets.GetPageAsync(query, ct);
                memory.Keep(tenantId, key, answer);
                return Of(answer);
            }
            catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                log.LogWarning(e, "The Widgets module could not answer for a {Kind} page of tenant {Tenant}; its last answer is used, or no widgets",
                    query.Kind, tenantId);
                memory.Failed(tenantId, now + WidgetsMemory.RetryAfter);
            }
        }
        var (known, last) = memory.Last(tenantId, key);
        return known ? Of(last) : null;
    }

    private static WidgetsPage? Of(WidgetsPage? page) => page is { IsEmpty: false } ? page : null;
}
