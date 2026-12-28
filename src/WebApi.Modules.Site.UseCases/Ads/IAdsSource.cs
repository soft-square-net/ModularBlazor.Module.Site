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

    /// <summary>
    /// Forwards one of the header-bidding calls the page's script makes (<see cref="AdsForward.Paths"/>) to the Ads Server and
    /// returns its answer; null when the Ads Server is not active for the tenant.
    /// </summary>
    Task<AdsReply?> ForwardAsync(AdsForward request, CancellationToken ct);
}

/// <summary>
/// A call the page's script makes to the Ads Server through the site's own origin: the floors and currency files, the
/// analytics report, the house ads (the decision, the counting events, and a creative's picture), and a video's ad plan with
/// its player's report. <see cref="Headers"/> are request headers to pass on (the CDN's country header, which the floors depend on).
/// </summary>
public sealed record AdsForward(string Method, string Path, IReadOnlyDictionary<string, string> Headers, byte[]? Body = null)
{
    public const string Floors = "floors";
    public const string Currency = "currency.json";
    public const string Analytics = "analytics";
    public const string House = "house";
    public const string HouseEvents = "house-events";
    public const string Plan = "plan";
    public const string VideoEvents = "video-events";

    /// <summary>The fixed paths forwarded (the media path, <see cref="Media"/>, is the one with an id).</summary>
    public static readonly IReadOnlySet<string> Paths = new HashSet<string>(StringComparer.Ordinal)
        { Floors, Currency, Analytics, House, HouseEvents, Plan, VideoEvents };

    /// <summary>The largest body forwarded: an analytics report, a house-ad request or a house-ad event (the Ads Server refuses larger ones).</summary>
    public const int MaxBodyBytes = 8 * 1024;

    /// <summary>The largest video player's report: it is sent in batches, and larger than the others (the Ads Server's own limit).</summary>
    public const int MaxVideoEventsBytes = 32 * 1024;

    /// <summary>What an ad plan may be asked with; nothing else of the page's query is passed on.</summary>
    public static readonly IReadOnlyList<string> PlanParameters = ["section", "lang", "post", "duration", "device", "page"];

    /// <summary>The query to pass on, encoded, with its <c>?</c>; empty without one (only <see cref="Plan"/> has one).</summary>
    public string Query { get; init; } = "";

    /// <summary>The path of a house creative's picture (<c>media/{id}</c>): a positive whole number only, never anything else.</summary>
    public static string Media(int id) => id > 0 ? "media/" + id.ToString(System.Globalization.CultureInfo.InvariantCulture)
        : throw new ArgumentOutOfRangeException(nameof(id), "A creative id is a positive number.");

    /// <summary>Whether <paramref name="path"/> is one the site forwards: a fixed path, or <c>media/</c> and 1 to 9 digits.</summary>
    public static bool IsAllowed(string path) =>
        Paths.Contains(path)
        || (path.StartsWith("media/", StringComparison.Ordinal) && path.Length is > 6 and <= 15
            && path.AsSpan(6).IndexOfAnyExceptInRange('0', '9') < 0 && path[6] != '0');
}

/// <summary>
/// The Ads Server's answer to a forwarded call, with the headers that say how to cache it. <see cref="Body"/> is raw bytes
/// (a picture is as good as JSON); <see cref="ContentType"/> is the Ads Server's own. The source follows a redirect to its own
/// gateway, and answers 502 for any other but one: a picture Storage keeps elsewhere (<see cref="Location"/>).
/// </summary>
public sealed record AdsReply(int Status, string? ContentType, byte[] Body, string? CacheControl, string? Vary)
{
    /// <summary>
    /// Where the reader's browser gets the picture (302), when Storage's public address sends it to a file store outside the
    /// gateway (S3 and the like, a short-lived signed link). An absolute http(s) address; the site itself never asks it.
    /// </summary>
    public string? Location { get; init; }
}

/// <summary>
/// What the Ads Server is asked for a post's page: its public id, section term (if any), language and the post's tags (the
/// Ads Server builds the bidders' contextual signals from them).
/// </summary>
/// <param name="Placed">The slots the page's design placed (<c>code@place</c> with an optional <c>~after</c>, at most 12): sent as
/// <c>placed=</c>, and part of the cache key. Null or empty for a page without ad markers.</param>
public sealed record AdsPageQuery(string PublicId, string? Section, string Language, IReadOnlyList<string>? Placed = null)
{
    public const int MaxTags = 10;
    public const int MaxTagLength = 40;

    /// <summary>The post's tags, as <see cref="Clean"/> leaves them; none by default.</summary>
    public IReadOnlyList<string> Tags { get; init; } = [];

    /// <summary>At most <see cref="MaxTags"/> tags: trimmed, empty ones and case-insensitive duplicates dropped, each cut to <see cref="MaxTagLength"/> characters.</summary>
    public static IReadOnlyList<string> Clean(IEnumerable<string?> tags)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();
        foreach (var raw in tags)
        {
            var tag = raw?.Trim();
            if (string.IsNullOrEmpty(tag)) continue;
            if (tag.Length > MaxTagLength)
            {
                // Never cut a surrogate pair in half.
                var length = char.IsHighSurrogate(tag[MaxTagLength - 1]) ? MaxTagLength - 1 : MaxTagLength;
                tag = tag[..length].TrimEnd();
            }
            if (tag.Length == 0 || !seen.Add(tag)) continue;
            result.Add(tag);
            if (result.Count == MaxTags) break;
        }
        return result;
    }
}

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
/// <param name="Placed">A slot the design placed (<c>placed: true</c>): its placeholder goes where the design's marker is
/// (<see cref="Pages.AdsMarkers"/>), not where a rule puts it.</param>
/// <param name="Reserve">The room to keep in the first paint, in pixels, on phones and from 768 px up (null: none known).</param>
public sealed record AdsSlot(string Id, string Type, int? After, bool Placed = false, AdsReserve? Reserve = null)
{
    public const string TopBanner = "top-banner";
    public const string InArticle = "in-article";
    public const string MobileAnchor = "mobile-anchor";
}

/// <summary>A slot's reserved height (0–1000 px) on phones and on wider screens.</summary>
public sealed record AdsReserve(int Mobile, int Desktop);

/// <summary>A placed slot the Ads Server did not accept, and why (<c>unknown-slot</c>, <c>limit</c>, <c>duplicate</c>, <c>kind-limit</c>, <c>in-article-max</c>).</summary>
public sealed record AdsRejection(string Place, string Reason);

/// <summary>
/// The Ads Server's config of one page (README "Ads", the contract with the Ads Server and MudTail's plugin): whether the
/// page has ads, the slots Site places, the consent tool, and the whole config as the plugin reads it.
/// </summary>
/// <param name="Config">The whole config as JSON, escaped for HTML (no <c>&lt;</c>, <c>&gt;</c> or <c>&amp;</c>), for the page.</param>
/// <param name="CmpPublisherId">The AdSense publisher id (<c>pub-…</c>) of Google's consent tool; null: no consent tag.</param>
/// <param name="PbsOrigin">Our Prebid Server's origin (<c>prebid.pbsUrl</c> of the config, scheme and authority); null: no header bidding there.</param>
public sealed partial record AdsPage(bool Enabled, string Config, IReadOnlyList<AdsSlot> Slots, string? CmpPublisherId, string? PbsOrigin = null,
    IReadOnlyList<AdsRejection>? Rejected = null)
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
                var placed = item["placed"] is JsonValue pv && pv.TryGetValue<bool>(out var pb) && pb;
                AdsReserve? reserve = item["reserve"] is JsonObject r && Number(r["mobile"]) is { } rm && Number(r["desktop"]) is { } rd
                    ? new AdsReserve(Math.Clamp(rm, 0, 1000), Math.Clamp(rd, 0, 1000)) : null;
                slots.Add(new AdsSlot(id, type, after, placed, reserve));
            }
        var rejected = new List<AdsRejection>();
        if (config["rejected"] is JsonArray rejections)
            foreach (var item in rejections.OfType<JsonObject>())
                if (Text(item["place"]) is { } place && SafeId().IsMatch(place) && Text(item["reason"]) is { } reason)
                    rejected.Add(new AdsRejection(place, reason));
        string? publisher = null;
        if (config["cmp"] is JsonObject cmp && Text(cmp["kind"]) == "google" && Text(cmp["publisherId"]) is { } pub
            && Publisher().Match(pub) is { Success: true } m)
            publisher = m.Groups[1].Value;
        string? pbs = null;
        if (config["prebid"] is JsonObject prebid && Text(prebid["pbsUrl"]) is { } url && Uri.TryCreate(url, UriKind.Absolute, out var pbsUri)
            && pbsUri.Scheme is "http" or "https" && pbsUri.UserInfo.Length == 0)
            pbs = pbsUri.GetLeftPart(UriPartial.Authority);
        return new AdsPage(enabled, config.ToJsonString(Html), slots, publisher, pbs, rejected);
    }

    private static int? Number(JsonNode? node) => node is JsonValue v && v.TryGetValue<int>(out var n) ? n : null;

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

    /// <summary>
    /// Request headers passed on to the Ads Server with the header-bidding calls: the ones CDNs put the viewer's country in.
    /// The Ads Server reads the one its settings name; the others are ignored there.
    /// </summary>
    public string[] ForwardHeaders { get; set; } =
        ["CF-IPCountry", "CloudFront-Viewer-Country", "X-Vercel-IP-Country", "X-Country-Code", "X-Geo-Country"];
}
