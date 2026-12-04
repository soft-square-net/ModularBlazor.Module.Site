namespace soft.square.net.WebApi.Modules.Site.Core.FormatAggregate;

/// <summary>
/// How the tenant's site chooses a post's format for a reader (Personalized Formatter F3), as Module.Readers last sent it
/// in <c>readers.site-settings-changed.v1</c>. The site keeps its own copy until it reads from Readers. One row per tenant;
/// without one, the module's settings (<c>Site:Formats:*</c>) apply.
/// </summary>
public sealed class FormatPolicy : AggregateRoot<int>, ITenantOwned
{
    public const int ConsentMaxLength = 20;
    public const int AllowedMaxLength = 1400;

    private FormatPolicy() { } // EF Core

    /// <summary>Set by the platform's TenantDbContext when the row is saved.</summary>
    public string TenantId { get; set; } = "";

    /// <summary><c>off</c>, <c>contextual</c>, <c>personalized</c> or <c>measure</c>.</summary>
    public string Consent { get; private set; } = "";

    /// <summary>The percent of consented readers shown another allowed format.</summary>
    public int Exploration { get; private set; }

    /// <summary>The allowed format keys, joined by commas.</summary>
    public string Allowed { get; private set; } = "";

    /// <summary>When Module.Readers sent the settings applied; an older event changes nothing.</summary>
    public DateTimeOffset OccurredAt { get; private set; }

    public static FormatPolicy Create(string consent, int exploration, IEnumerable<string> allowed, DateTimeOffset occurredAt)
    {
        var policy = new FormatPolicy();
        policy.Apply(consent, exploration, allowed, occurredAt);
        return policy;
    }

    /// <summary>Applies settings unless newer ones were applied already (events can arrive out of order).</summary>
    public bool Apply(string consent, int exploration, IEnumerable<string> allowed, DateTimeOffset occurredAt)
    {
        if (Consent.Length > 0 && occurredAt <= OccurredAt) return false;
        var joined = string.Join(',', allowed);
        if (consent.Length is 0 or > ConsentMaxLength || joined.Length > AllowedMaxLength)
            throw new DomainException("The format settings are too long.");
        Consent = consent;
        Exploration = exploration;
        Allowed = joined;
        OccurredAt = occurredAt;
        return true;
    }
}
