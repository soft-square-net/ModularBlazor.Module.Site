namespace soft.square.net.WebApi.Modules.Site.UseCases.Audience;

/// <summary>
/// The tenant's Audience service (<c>ModularBlazor.Module.Audience</c>), through its anonymous public API
/// (<c>/api/audience/public/…</c>): the consent wording the sign-up form shows, and the four calls the page's script makes.
/// </summary>
public interface IAudienceSource
{
    /// <summary>The consent texts in force and their version, in <c>ar</c> or <c>en</c>; null without the Audience service (404, 401).</summary>
    Task<AudienceWording?> GetWordingAsync(string language, CancellationToken ct);

    /// <summary>One of the public calls, sent as it is; null without the Audience service. Its answer, whatever the status, is the reply.</summary>
    Task<AudienceReply?> ForwardAsync(AudienceForward request, CancellationToken ct);
}

/// <param name="Version">The wording version the service records with a consent; the form sends back the one it showed.</param>
public sealed record AudienceWording(string Version, string Language, string Newsletter, string AdId);

/// <param name="Path">One of <see cref="AudienceForward.Paths"/>.</param>
/// <param name="Token">The link's token (confirm, unsubscribe, withdraw-ad-id), already checked to be URL-safe.</param>
/// <param name="Headers">Only what Site names: the reader's address under <see cref="AudienceOptions.ClientIpHeader"/>.</param>
public sealed record AudienceForward(string Method, string Path, string? Token, IReadOnlyDictionary<string, string> Headers, byte[]? Body = null)
{
    public const string Subscribe = "subscribe";
    public const string Confirm = "confirm";
    public const string Unsubscribe = "unsubscribe";
    public const string WithdrawAdId = "withdraw-ad-id";

    public static readonly IReadOnlySet<string> Paths =
        new HashSet<string>(StringComparer.Ordinal) { Subscribe, Confirm, Unsubscribe, WithdrawAdId };

    /// <summary>A sign-up is an address and a few flags.</summary>
    public const int MaxBodyBytes = 2 * 1024;
}

public sealed record AudienceReply(int Status, string? ContentType, byte[] Body);

public sealed class AudienceOptions
{
    /// <summary>
    /// Off by default: the sign-up pages and their forwarding exist only when the site turns them on, which it should do
    /// only once the consent wording (a draft in the Audience module) has been approved.
    /// </summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// The header the reader's address is sent in, for the Audience service's per-client limit (without it, the service would
    /// count every reader as Site). The Audience service must read the same header (<c>Audience:ClientIpHeader</c>), and
    /// your front end must strip it from outside requests. Empty: not sent.
    /// </summary>
    public string ClientIpHeader { get; set; } = "X-Client-IP";

    /// <summary>The site's privacy policy, linked from the sign-up form: a site path (<c>/privacy</c>) or an https address. Empty: no link.</summary>
    public string PrivacyUrl { get; set; } = "";

    /// <summary>
    /// The UID2 operator's opt-out page, linked from the opt-out page (the reader may opt out there too). Empty: no link.
    /// An https address.
    /// </summary>
    public string Uid2OptOutUrl { get; set; } = "";
}
