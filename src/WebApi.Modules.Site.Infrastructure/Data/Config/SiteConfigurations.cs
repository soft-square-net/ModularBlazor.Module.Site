using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using soft.square.net.WebApi.Modules.Site.Core.CacheAggregate;
using soft.square.net.WebApi.Modules.Site.Core.FormatAggregate;
using soft.square.net.WebApi.Modules.Site.Core.PublicationAggregate;

namespace soft.square.net.WebApi.Modules.Site.Infrastructure.Data.Config;

public sealed class CacheStampConfiguration : IEntityTypeConfiguration<CacheStamp>
{
    public void Configure(EntityTypeBuilder<CacheStamp> stamp)
    {
        stamp.ToTable("cache_stamps");
        // One per tenant: of two first events at once, one save fails and the platform delivers that event again.
        stamp.HasIndex(s => s.TenantId).IsUnique();
    }
}

public sealed class PublicationStateConfiguration : IEntityTypeConfiguration<PublicationState>
{
    public void Configure(EntityTypeBuilder<PublicationState> state)
    {
        state.ToTable("publication_states");
        state.Property(s => s.PublicId).HasMaxLength(PublicationState.PublicIdMaxLength);
        state.HasIndex(s => new { s.TenantId, s.PublicId }).IsUnique();
        // Two events of one post at once: the loser fails and is delivered again.
        state.Property(s => s.Version).IsConcurrencyToken();
    }
}

public sealed class FormatPolicyConfiguration : IEntityTypeConfiguration<FormatPolicy>
{
    public void Configure(EntityTypeBuilder<FormatPolicy> policy)
    {
        policy.ToTable("format_policies");
        policy.Property(p => p.Consent).HasMaxLength(FormatPolicy.ConsentMaxLength);
        policy.Property(p => p.Allowed).HasMaxLength(FormatPolicy.AllowedMaxLength);
        // One per tenant: of two first events at once, one save fails and the platform delivers that event again.
        policy.HasIndex(p => p.TenantId).IsUnique();
    }
}
