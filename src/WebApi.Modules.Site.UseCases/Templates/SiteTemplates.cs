using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Site.UseCases.Caching;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;

namespace soft.square.net.WebApi.Modules.Site.UseCases.Templates;

/// <summary>
/// What the SiteTemplates module last answered for each tenant's page kinds, and what failed lately and is not asked again
/// for a while (a module singleton).
/// </summary>
public sealed class TemplatesMemory
{
    public static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(10);

    public const int MaxEntries = 10_000;

    private readonly ConcurrentDictionary<string, PageLayout?> _pages = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, SiteMenu?> _menus = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _failedUntil = new(StringComparer.Ordinal);

    public void Keep(string key, PageLayout? answer)
    {
        if (_pages.Count >= MaxEntries) _pages.Clear();
        _pages[key] = answer;
    }

    public PageLayout? Last(string key) => _pages.GetValueOrDefault(key);

    public void KeepMenu(string key, SiteMenu? answer)
    {
        if (_menus.Count >= MaxEntries) _menus.Clear();
        _menus[key] = answer;
    }

    public SiteMenu? LastMenu(string key) => _menus.GetValueOrDefault(key);

    public void Failed(string key, DateTimeOffset until)
    {
        if (_failedUntil.Count >= MaxEntries) _failedUntil.Clear();
        _failedUntil[key] = until;
    }

    public bool IsFailing(string key, DateTimeOffset now) => _failedUntil.TryGetValue(key, out var until) && until > now;
}

/// <summary>
/// The tenant's templates and the fixed lists their <c>posts</c> regions show (scoped). <b>Fail open:</b> without the module,
/// or when it fails and has no last answer, a page has its built-in layout; a list that fails or whose source is gone leaves
/// its region out. Neither ever fails a page.
/// </summary>
public sealed class SiteTemplates(ISiteTemplatesSource templates, SiteCache cache, ICacheStamps stamps, ITenantContext tenant,
    IOptionsMonitor<SiteOptions> options, TemplatesMemory memory, TimeProvider clock, ILogger<SiteTemplates> log)
{
    private const char Sep = (char)10;

    /// <summary>
    /// The template of a kind of page in a language; null when it has none (or the module is off, absent or failing).
    /// <paramref name="section"/>: the section the page is about, which may have a template of its own. The module answers
    /// with all of them at once, so what is asked and kept does not depend on the address a reader opens.
    /// </summary>
    public async Task<PageLayout?> PageAsync(string kind, string language, CancellationToken ct, string? section = null)
    {
        if (!options.CurrentValue.Templates.Enabled) return null;
        var tenantId = tenant.Required.Id;
        var key = $"{tenantId}{Sep}{kind}{Sep}{language}";
        var now = clock.GetUtcNow();
        if (!memory.IsFailing(key, now))
        {
            try
            {
                // Under the tenant's stamp, which sitetemplates.changed.v1 renews: a saved template shows at once.
                var answer = cache.Enabled && await cache.StampAsync(tenantId, stamps, ct) is { } stamp
                    ? await cache.GetAsync($"{tenantId}{Sep}{stamp:n}{Sep}template{Sep}{kind}{Sep}{language}", Size,
                        () => templates.GetPageAsync(kind, language, CancellationToken.None), ct)
                    : await templates.GetPageAsync(kind, language, ct);
                memory.Keep(key, answer);
                return Of(answer?.For(section));
            }
            catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                log.LogWarning(e, "SiteTemplates could not answer for a {Kind} page of tenant {Tenant}; its last answer is used, or the built-in layout",
                    kind, tenantId);
                memory.Failed(key, now + TemplatesMemory.RetryAfter);
            }
        }
        return Of(memory.Last(key)?.For(section));
    }

    /// <summary>The main menu in a language; null when none was made (or the module is off, absent or failing without a last answer).</summary>
    public async Task<SiteMenu?> MenuAsync(string language, CancellationToken ct)
    {
        if (!options.CurrentValue.Templates.Enabled) return null;
        var tenantId = tenant.Required.Id;
        var key = $"{tenantId}{Sep}menu{Sep}{language}";
        var now = clock.GetUtcNow();
        if (!memory.IsFailing(key, now))
        {
            try
            {
                var answer = cache.Enabled && await cache.StampAsync(tenantId, stamps, ct) is { } stamp
                    ? await cache.GetAsync($"{tenantId}{Sep}{stamp:n}{Sep}menu{Sep}{language}", Size,
                        () => templates.GetMenuAsync(language, CancellationToken.None), ct)
                    : await templates.GetMenuAsync(language, ct);
                memory.KeepMenu(key, answer);
                return Of(answer);
            }
            catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                log.LogWarning(e, "SiteTemplates could not answer for the menu of tenant {Tenant}; its last answer is used, or the home page's sections", tenantId);
                memory.Failed(key, now + TemplatesMemory.RetryAfter);
            }
        }
        return Of(memory.LastMenu(key));
    }

    /// <summary>A region's list; null when it cannot be had (the region is then left out).</summary>
    public async Task<SiteList?> ListAsync(ISiteSource source, SiteListQuery query, CancellationToken ct)
    {
        var key = $"{tenant.Required.Id}{Sep}list{Sep}{query.Language}{Sep}{query.Kind}{Sep}{query.Subject}";
        var now = clock.GetUtcNow();
        if (memory.IsFailing(key, now)) return null;
        try
        {
            return await source.ListAsync(query, ct);
        }
        catch (SiteSourceException e)
        {
            log.LogWarning(e, "A template's {Kind} list could not be read; its region is left out", query.Kind);
            memory.Failed(key, now + TemplatesMemory.RetryAfter);
            return null;
        }
    }

    private static int Size(PageLayout? page) => page is null ? 0
        : page.Rows.Sum(r => r.Sum(c => 100 + (c.Title?.Length ?? 0) + (c.Text?.Length ?? 0) + (c.Value?.Length ?? 0)))
            + (page.Sections?.Sum(s => s.Key.Length + Size(s.Value)) ?? 0);

    private static int Size(SiteMenu? menu) =>
        menu?.Entries.Sum(e => 100 + e.Term.Length + e.Title.Length + e.Entries.Sum(s => 100 + s.Term.Length + s.Title.Length)) ?? 0;

    // An editor's menu without entries is a choice (no menu); "none was made" is not.
    private static SiteMenu? Of(SiteMenu? menu) => ReferenceEquals(menu, SiteMenu.None) ? null : menu;

    private static PageLayout? Of(PageLayout? page) => page is { IsEmpty: false } ? page : null;
}
