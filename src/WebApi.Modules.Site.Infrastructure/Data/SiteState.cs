using Microsoft.EntityFrameworkCore;
using soft.square.net.WebApi.Modules.Site.Core.CacheAggregate;
using soft.square.net.WebApi.Modules.Site.Core.FormatAggregate;
using soft.square.net.WebApi.Modules.Site.Core.PublicationAggregate;
using soft.square.net.WebApi.Modules.Site.UseCases.Events;
using soft.square.net.WebApi.Modules.Site.UseCases.Formats;

namespace soft.square.net.WebApi.Modules.Site.Infrastructure.Data;

/// <summary>
/// <see cref="ISiteState"/> over the tenant's DbContext. It stages changes and never saves: an event's changes are saved
/// by the platform's inbox, in one transaction with the row that marks the event handled.
/// </summary>
public sealed class SiteState(SiteDbContext db, TimeProvider clock) : ISiteState
{
    public async Task<Guid> ReadAsync(CancellationToken ct) =>
        await db.CacheStamps.AsNoTracking().Select(s => (Guid?)s.Value).FirstOrDefaultAsync(ct) ?? Guid.Empty;

    public async Task RenewStampAsync(CancellationToken ct)
    {
        var stamp = db.CacheStamps.Local.FirstOrDefault() ?? await db.CacheStamps.FirstOrDefaultAsync(ct);
        if (stamp is null) db.CacheStamps.Add(CacheStamp.Create(clock.GetUtcNow()));
        else stamp.Renew(clock.GetUtcNow());
    }

    public async Task RecordAsync(string publicId, int version, bool gone, DateTimeOffset at, CancellationToken ct)
    {
        var state = db.PublicationStates.Local.FirstOrDefault(s => s.PublicId == publicId)
                    ?? await db.PublicationStates.FirstOrDefaultAsync(s => s.PublicId == publicId, ct);
        if (state is null) db.PublicationStates.Add(PublicationState.Create(publicId, version, gone, at));
        else state.Apply(version, gone, at);
    }

    public async Task<bool> IsGoneAsync(string publicId, CancellationToken ct)
    {
        // Compared again here: some databases' collations ignore case.
        var rows = await db.PublicationStates.AsNoTracking().Where(s => s.PublicId == publicId)
            .Select(s => new { s.PublicId, s.Gone }).ToListAsync(ct);
        return rows.Any(r => r.PublicId == publicId && r.Gone);
    }

    public async Task<SiteFormats?> FormatsAsync(CancellationToken ct) =>
        await db.FormatPolicies.AsNoTracking().FirstOrDefaultAsync(ct) is { } policy
            ? SiteFormats.Of(policy.Consent, policy.Exploration, policy.Allowed.Split(',', StringSplitOptions.RemoveEmptyEntries))
            : null;

    public async Task<bool> SetFormatsAsync(SiteFormats formats, DateTimeOffset at, CancellationToken ct)
    {
        var policy = db.FormatPolicies.Local.FirstOrDefault() ?? await db.FormatPolicies.FirstOrDefaultAsync(ct);
        if (policy is not null) return policy.Apply(formats.Consent, formats.Exploration, formats.Allowed, at);
        db.FormatPolicies.Add(FormatPolicy.Create(formats.Consent, formats.Exploration, formats.Allowed, at));
        return true;
    }
}
