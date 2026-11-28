namespace soft.square.net.WebApi.Modules.Site.Core.CacheAggregate;

/// <summary>
/// The tenant's cache stamp: a random value that is replaced whenever something the public site shows may have changed.
/// Every cached answer is filed under the stamp it was read at, so a new stamp retires all of the tenant's answers on
/// every replica that reads it. One row per tenant.
/// </summary>
public sealed class CacheStamp : AggregateRoot<int>, ITenantOwned
{
    private CacheStamp() { } // EF Core

    /// <summary>Set by the platform's TenantDbContext when the row is saved.</summary>
    public string TenantId { get; set; } = "";

    public Guid Value { get; private set; }

    public DateTimeOffset ChangedAt { get; private set; }

    public static CacheStamp Create(DateTimeOffset now)
    {
        var stamp = new CacheStamp();
        stamp.Renew(now);
        return stamp;
    }

    /// <summary>A new value, never one that was used before: two changes at once cannot cancel each other out.</summary>
    public void Renew(DateTimeOffset now)
    {
        Value = Guid.NewGuid();
        ChangedAt = now;
    }
}
