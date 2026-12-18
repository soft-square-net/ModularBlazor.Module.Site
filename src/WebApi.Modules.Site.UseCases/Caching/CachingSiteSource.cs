using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;

namespace soft.square.net.WebApi.Modules.Site.UseCases.Caching;

/// <summary>
/// An <see cref="ISiteSource"/> behind the <see cref="SiteCache"/> (scoped). Every key carries the tenant, its cache
/// stamp and the language. "Not found" answers are kept too: the next publication retires them with the rest.
/// </summary>
public sealed class CachingSiteSource(ISiteSource source, SiteCache cache, ICacheStamps stamps, ITenantContext tenant) : ISiteSource
{
    public Task<SiteResolution> ResolveAsync(string path, string? culture, CancellationToken ct) =>
        CachedAsync("resolve", culture, path,
            r => (r.Location?.Length ?? 0) + (r.Post is null ? 0 : Size(r.Post)),
            token => source.ResolveAsync(path, culture, token), ct);

    public Task<SitePost?> GetPostAsync(string publicId, string? culture, CancellationToken ct) =>
        CachedAsync<SitePost?>("post", culture, publicId, p => Size(p!),
            token => source.GetPostAsync(publicId, culture, token), ct);

    /// <summary>Each view is its own entry (<c>view</c>, <c>view:desktop</c>, <c>amp</c>); a new stamp retires them all.</summary>
    public Task<SiteDesignPage?> GetViewAsync(string publicId, string culture, SiteView view, CancellationToken ct) =>
        CachedAsync<SiteDesignPage?>(view switch { SiteView.Amp => "amp", SiteView.Page => "view", _ => "view:" + view.ToString().ToLowerInvariant() },
            culture, publicId, page => page!.Html.Length, token => source.GetViewAsync(publicId, culture, view, token), ct);

    /// <summary>The format is part of the key (the request's key is checked before this: no line break).</summary>
    public Task<string?> GetFormatAsync(string publicId, string culture, string format, CancellationToken ct) =>
        CachedAsync<string?>("format", culture, $"{publicId}\n{format}", html => html!.Length,
            token => source.GetFormatAsync(publicId, culture, format, token), ct);

    public Task<SiteListPage> ListPublishedAsync(int page, int pageSize, CancellationToken ct) =>
        CachedAsync("list", null, $"{page}/{pageSize}",
            list => list.Items.Sum(i => 100 + i.Addresses.Sum(a => a.Path.Length + 20)),
            token => source.ListPublishedAsync(page, pageSize, token), ct);

    /// <summary>Kept per language and query (the subject comes from a checked path segment: no line break).</summary>
    public Task<SiteList?> ListAsync(SiteListQuery query, CancellationToken ct) =>
        CachedAsync<SiteList?>("lists", query.Language,
            $"{query.Kind}\n{query.Subject}\n{query.Page}\n{query.PageSize}\n{query.Display}\n{query.Heading}",
            list => list!.Items.Sum(i => 200 + i.Title.Length + (i.Summary?.Length ?? 0) + i.Path.Length + (i.Html?.Length ?? 0)),
            token => source.ListAsync(query, token), ct);

    /// <summary>A change of the kinds raises no event: it shows after the cache's lifetime.</summary>
    public Task<IReadOnlyList<SitePostKind>> ListKindsAsync(CancellationToken ct) =>
        CachedAsync("kinds", null, "",
            kinds => kinds.Sum(k => 100 + k.Key.Length + k.UrlPrefix.Length + k.Names.Sum(n => n.Key.Length + n.Value.Length)),
            source.ListKindsAsync, ct);

    private async Task<T> CachedAsync<T>(string kind, string? culture, string id, Func<T, int> size,
        Func<CancellationToken, Task<T>> read, CancellationToken ct)
    {
        var tenantId = tenant.Required.Id;
        if (!cache.Enabled || await cache.StampAsync(tenantId, stamps, ct) is not { } stamp)
            return await read(ct);
        // What comes from a request (the language and the address) has no line break: both are checked before this.
        var key = $"{tenantId}\n{stamp:n}\n{kind}\n{culture}\n{id}";
        return await cache.GetAsync(key, size, () => read(CancellationToken.None), ct);
    }

    private static int Size(SitePost post) =>
        post.Title.Length + (post.Body?.Length ?? 0) + (post.Summary?.Length ?? 0) + post.Document.GetRawText().Length;
}
