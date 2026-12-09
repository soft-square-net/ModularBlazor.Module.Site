using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace soft.square.net.WebApi.Modules.Site.UseCases.Ads;

/// <summary>
/// The Ads Server's public answers for the site (<c>/api/ads/public/…</c>, anonymous, the tenant in <c>X-Tenant</c>): the
/// ads of a post's page and the site's <c>ads.txt</c>. Every method throws <see cref="Sources.SiteSourceException"/> when
/// the Ads Server cannot answer; "the Ads Server is not active for the tenant" (nothing mapped at the route) is an answer:
/// null.
/// </summary>
public interface IAdsSource
{
    /// <summary>
    /// <c>GET page?post=&amp;section=&amp;lang=</c>: the page's ads; <see cref="AdsPage.None"/> when the Ads Server has none
    /// for it (ads off, its section off, the post off); null when the Ads Server is not active.
    /// </summary>
    Task<AdsPage?> GetPageAsync(AdsPageQuery query, CancellationToken ct);

    /// <summary><c>GET ads.txt</c> as the Ads Server answers it (200, its own 404, or 503); null when it is not active.</summary>
    Task<AdsFile?> GetAdsTxtAsync(CancellationToken ct);
}

/// <summary>What the Ads Server is asked for a post's page: its public id, section term (if any) and language.</summary>
public sealed record AdsPageQuery(string PublicId, string? Section, string Language);

/// <summary>The site's <c>ads.txt</c> as the Ads Server answered it.</summary>
public sealed record AdsFile(int Status, string? ContentType, string Body, string? CacheControl);

/// <summary>Whether the tenant's Ads Server answered.</summary>
public enum AdsState
{
    /// <summary>Not installed or not active for the tenant: no ads.</summary>
    Absent,
    /// <summary>It answered (now, or its last answer is used).</summary>
    Active,
    /// <summary>It could not answer and there is no last answer: no ads (never a failed page).</summary>
    Unavailable
}

/// <summary>A slot of the page config: where Site puts its placeholder (MudTail's <c>ads</c> plugin fills it).</summary>
/// <param name="After">In-article slots: after this many paragraphs of the article.</param>
public sealed record AdsSlot(string Id, string Type, int? After)
{
    public const string TopBanner = "top-banner";
    public const string InArticle = "in-article";
    public const string MobileAnchor = "mobile-anchor";
}

/// <summary>
/// The Ads Server's config of one page (README "Ads", the contract with the Ads Server and MudTail's plugin): whether the
/// page has ads, the slots Site places, the consent tool, and the whole config as the plugin reads it.
/// </summary>
/// <param name="Config">The whole config as JSON, escaped for HTML (no <c>&lt;</c>, <c>&gt;</c> or <c>&amp;</c>), for the page.</param>
/// <param name="CmpPublisherId">The AdSense publisher id (<c>pub-…</c>) of Google's consent tool; null: no consent tag.</param>
public sealed partial record AdsPage(bool Enabled, string Config, IReadOnlyList<AdsSlot> Slots, string? CmpPublisherId)
{
    /// <summary>A page without ads.</summary>
    public static readonly AdsPage None = new(false, "{}", [], null);

    /// <summary>JavaScriptEncoder.Default escapes &lt;, &gt;, &amp; and quotes, so the JSON cannot end its script block.</summary>
    private static readonly JsonSerializerOptions Html = new();

    /// <summary>
    /// The config from the Ads Server's JSON. Slots with an unsafe id or no type are left out (the plugin then has nothing
    /// to fill). Throws <see cref="JsonException"/> when it is not a JSON object.
    /// </summary>
    public static AdsPage Parse(string json)
    {
        if (JsonNode.Parse(json) is not JsonObject config) throw new JsonException("The ads config is not a JSON object.");
        var enabled = config["enabled"] is JsonValue on && on.TryGetValue<bool>(out var e) && e;
        var slots = new List<AdsSlot>();
        if (config["slots"] is JsonArray items)
            foreach (var item in items.OfType<JsonObject>())
            {
                if (Text(item["id"]) is not { } id || !SafeId().IsMatch(id) || Text(item["type"]) is not { } type) continue;
                int? after = item["after"] is JsonValue a && a.TryGetValue<int>(out var n) ? n : null;
                slots.Add(new AdsSlot(id, type, after));
            }
        string? publisher = null;
        if (config["cmp"] is JsonObject cmp && Text(cmp["kind"]) == "google" && Text(cmp["publisherId"]) is { } pub
            && Publisher().Match(pub) is { Success: true } m)
            publisher = m.Groups[1].Value;
        return new AdsPage(enabled, config.ToJsonString(Html), slots, publisher);
    }

    private static string? Text(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<string>(out var s) && s.Length > 0 ? s : null;

    [GeneratedRegex("^[A-Za-z0-9_-]{1,64}$")]
    private static partial Regex SafeId();

    /// <summary><c>ca-pub-123…</c> or <c>pub-123…</c>; the consent tag's address takes <c>pub-…</c>.</summary>
    [GeneratedRegex("^(?:ca-)?(pub-[0-9]{6,20})$")]
    private static partial Regex Publisher();
}

/// <summary>Ads on the public pages (<c>Site:Ads:*</c>).</summary>
public sealed class AdsOptions
{
    public const string DefaultPluginUrl = "/_content/soft.square.net.UI.MudTail/js/plugins/mudtail.ads.site.js";

    /// <summary>False: no tenant's pages show ads, whatever its Ads Server says (<c>/ads.txt</c> is still served).</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>The site edition of MudTail's ads plugin, on the site's own host (the CSP allows <c>'self'</c>).</summary>
    public string PluginUrl { get; set; } = DefaultPluginUrl;
}
