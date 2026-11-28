namespace soft.square.net.WebApi.Modules.Site.Core.PublicationAggregate;

/// <summary>
/// Whether a post the site heard about is published or was taken down, from Content's publication events. Its one use is
/// the AMP address <c>/amp/{publicId}/{slug}</c>: it has no URL prefix, so Content cannot be asked whether the post is
/// <em>gone</em> (410) or never existed (404). Content's answer always comes first: this row is read only when Content
/// says the post is not published.
/// </summary>
public sealed class PublicationState : AggregateRoot<int>, ITenantOwned
{
    public const int PublicIdMaxLength = 64;

    private PublicationState() { } // EF Core

    /// <summary>Set by the platform's TenantDbContext when the row is saved.</summary>
    public string TenantId { get; set; } = "";

    public string PublicId { get; private set; } = "";

    /// <summary>The post's version in the newest event applied; it only grows.</summary>
    public int Version { get; private set; }

    public bool Gone { get; private set; }

    public DateTimeOffset At { get; private set; }

    public static PublicationState Create(string publicId, int version, bool gone, DateTimeOffset at)
    {
        if (string.IsNullOrWhiteSpace(publicId) || publicId.Length > PublicIdMaxLength)
            throw new DomainException($"A publication state needs a public id (at most {PublicIdMaxLength} characters).");
        return new PublicationState { PublicId = publicId, Version = version, Gone = gone, At = at };
    }

    /// <summary>Applies an event unless a newer one was already applied (events can arrive out of order).</summary>
    public void Apply(int version, bool gone, DateTimeOffset at)
    {
        if (version <= Version) return;
        Version = version;
        Gone = gone;
        At = at;
    }
}
