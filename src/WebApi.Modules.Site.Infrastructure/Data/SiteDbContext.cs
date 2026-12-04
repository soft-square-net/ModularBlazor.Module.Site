using System.Reflection;
using Microsoft.EntityFrameworkCore;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Data;
using soft.square.net.WebApi.Modules.Site.Core.CacheAggregate;
using soft.square.net.WebApi.Modules.Site.Core.FormatAggregate;
using soft.square.net.WebApi.Modules.Site.Core.PublicationAggregate;

namespace soft.square.net.WebApi.Modules.Site.Infrastructure.Data;

/// <summary>
/// The module's tenant data: schema "site" in each tenant's database (table prefix on engines without schemas). It holds
/// no content: only the cache stamp, which posts were taken down, the reader-format settings, and the platform's integration inbox (and outbox,
/// unused: the module publishes nothing). The migrations, one set per engine, are in <c>Data/Migrations/&lt;Provider&gt;</c>.
/// </summary>
public sealed class SiteDbContext(DbContextOptions<SiteDbContext> options, ITenantContext tenant) : TenantDbContext(options, tenant)
{
    protected override string Schema => "site";

    protected override bool UsesIntegrationEvents => true;

    public DbSet<CacheStamp> CacheStamps => Set<CacheStamp>();

    public DbSet<PublicationState> PublicationStates => Set<PublicationState>();

    /// <summary>The reader-format settings Module.Readers sent (one row per tenant).</summary>
    public DbSet<FormatPolicy> FormatPolicies => Set<FormatPolicy>();

    protected override void ConfigureModel(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(Assembly.GetExecutingAssembly());
}
