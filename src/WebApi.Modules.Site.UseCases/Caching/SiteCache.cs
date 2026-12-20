using System.Collections.Concurrent;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace soft.square.net.WebApi.Modules.Site.UseCases.Caching;

/// <summary>The current tenant's cache stamp, as stored.</summary>
public interface ICacheStamps
{
    /// <summary>The stamp now; <see cref="Guid.Empty"/> when no event arrived yet.</summary>
    Task<Guid> ReadAsync(CancellationToken ct);
}

/// <summary>
/// One replica's memory of what the source answered (a module singleton, disposed on unload). An entry lives at most
/// <see cref="SiteOptions.CacheSeconds"/> and is never served past it, even when the source fails: a stale copy of a
/// taken-down post does not outlive its lifetime. Concurrent requests for one key share one call. Failures are not kept.
/// </summary>
public sealed class SiteCache : IDisposable
{
    private readonly MemoryCache _entries;
    private readonly ConcurrentDictionary<string, Lazy<Task<object?>>> _pending = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, (Guid Stamp, DateTimeOffset ReadAt)> _stamps = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _stampReads = new(StringComparer.Ordinal);
    private readonly IOptionsMonitor<SiteOptions> _options;
    private readonly TimeProvider _clock;
    private readonly ILogger<SiteCache> _log;

    private sealed record Entry(object? Value, DateTimeOffset ExpiresAt);

    public SiteCache(IOptionsMonitor<SiteOptions> options, TimeProvider clock, ILogger<SiteCache> log)
    {
        _options = options;
        _clock = clock;
        _log = log;
        // Sizes are counted in characters, two bytes each in memory.
        _entries = new MemoryCache(new MemoryCacheOptions { SizeLimit = Math.Max(1, options.CurrentValue.CacheSizeMegabytes) * 1024L * 512 });
    }

    public bool Enabled => _options.CurrentValue.CacheSeconds > 0;

    /// <summary>
    /// The tenant's stamp, read at most every <see cref="SiteOptions.StampCheckSeconds"/>. Null when it cannot be read:
    /// the caller then goes to the source and keeps nothing, since it cannot know whether its copies are still good.
    /// </summary>
    public async Task<Guid?> StampAsync(string tenant, ICacheStamps stamps, CancellationToken ct)
    {
        var now = _clock.GetUtcNow();
        if (_stamps.TryGetValue(tenant, out var known)
            && now - known.ReadAt < TimeSpan.FromSeconds(_options.CurrentValue.StampCheckSeconds))
            return known.Stamp;
        var gate = _stampReads.GetOrAdd(tenant, _ => new SemaphoreSlim(1, 1));
        // A request that waited takes what the one before it just read.
        var waited = !await gate.WaitAsync(0, ct);
        if (waited) await gate.WaitAsync(ct);
        try
        {
            if (waited && _stamps.TryGetValue(tenant, out var read) && read.ReadAt >= now) return read.Stamp;
            var stamp = await stamps.ReadAsync(ct);
            _stamps[tenant] = (stamp, now);
            return stamp;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            _log.LogWarning(e, "The site cache stamp of tenant {Tenant} could not be read; the cache is bypassed", tenant);
            return null;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <param name="key">The whole key: tenant, stamp, what is read, language and address.</param>
    /// <param name="size">The weight of a value, in characters.</param>
    /// <param name="read">Reads from the source. The call is shared, so it must not depend on one request's cancellation.</param>
    /// <param name="keep">Whether an answer may be kept (all of them when null): a passing failure is shared, not kept.</param>
    public async Task<T> GetAsync<T>(string key, Func<T, int> size, Func<Task<T>> read, CancellationToken ct, Func<T, bool>? keep = null)
    {
        if (_entries.TryGetValue(key, out Entry? hit) && hit is not null && hit.ExpiresAt > _clock.GetUtcNow())
            return (T)hit.Value!;

        var call = _pending.GetOrAdd(key, k => new Lazy<Task<object?>>(() => ReadAndKeepAsync(k, size, read, keep)));
        return (T)(await call.Value.WaitAsync(ct))!;
    }

    private async Task<object?> ReadAndKeepAsync<T>(string key, Func<T, int> size, Func<Task<T>> read, Func<T, bool>? keep)
    {
        await Task.Yield(); // never finish (and remove the pending call) before it is registered
        try
        {
            // The lifetime counts from before the read: what it returns is at least that fresh.
            var lifetime = TimeSpan.FromSeconds(_options.CurrentValue.CacheSeconds);
            var expires = _clock.GetUtcNow() + lifetime;
            var value = await read();
            if (lifetime > TimeSpan.Zero && (keep is null || keep(value)))
                _entries.Set(key, new Entry(value, expires), new MemoryCacheEntryOptions
                {
                    AbsoluteExpirationRelativeToNow = lifetime,
                    Size = key.Length + 200 + (value is null ? 0 : size((T)value))
                });
            return value;
        }
        finally
        {
            _pending.TryRemove(key, out _);
        }
    }

    public void Dispose() => _entries.Dispose();
}
