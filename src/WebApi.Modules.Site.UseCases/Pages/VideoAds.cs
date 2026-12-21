using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml;

namespace soft.square.net.WebApi.Modules.Site.UseCases.Pages;

/// <summary>
/// Ads in the videos of a page that shows ads: each MudTail player (<c>data-mud="video"</c>) gets the address of its ad plan
/// (<c>data-ad-plan-src</c>, the Ads Server's plan through <c>/_ads/plan</c>) and of its report (<c>data-report-url</c>), and the
/// page one script that passes on the viewer's consent answer. The Ads Server answers "no ads" (204) while video ads are off
/// there. A player that brings its own plan (the <c>adPlan</c> a video editor saved, or an address) keeps it. The page is the
/// same for every viewer: nothing of the reader is written in it.
/// </summary>
public static partial class VideoAds
{
    public const string PlanUrl = "/_ads/plan";
    public const string ReportUrl = "/_ads/video-events";

    /// <param name="section">The post's section term, as the page's ads were asked for (null: none).</param>
    /// <param name="page">The page's public address; only an https one is passed on (Google wants it with its request).</param>
    public static string Apply(string html, string? section, string language, string publicId, string? page)
    {
        var any = false;
        html = Player().Replace(html, match =>
        {
            any = true;
            var tag = match.Value;
            var add = "";
            if (!tag.Contains("data-ad-plan-src=", StringComparison.OrdinalIgnoreCase) && !HasOwnPlan(html, match))
                add += Attribute("data-ad-plan-src", Plan(section, language, publicId, page, Duration(html, tag)));
            if (!tag.Contains("data-report-url=", StringComparison.OrdinalIgnoreCase))
                add += Attribute("data-report-url", ReportUrl);
            return tag[..^1] + add + ">";
        });
        return any ? PageInjection.InHead(html, "<script type=\"module\">" + ConsentScript + "</script>") : html;
    }

    private static string Plan(string? section, string language, string publicId, string? page, double? duration) =>
        PlanUrl + "?" + string.Join('&', new (string Name, string? Value)[]
            {
                ("section", section), ("lang", language), ("post", publicId),
                ("duration", duration?.ToString("0.###", CultureInfo.InvariantCulture)),
                ("page", page is not null && page.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? page : null)
            }.Where(p => !string.IsNullOrEmpty(p.Value)).Select(p => p.Name + "=" + Uri.EscapeDataString(p.Value!)));

    private static string Attribute(string name, string value) => " " + name + "=\"" + WebUtility.HtmlEncode(value) + "\"";

    /// <summary>Whether the player's inline options (the JSON script inside its element) name an ad plan.</summary>
    private static bool HasOwnPlan(string html, Match player)
    {
        var from = player.Index + player.Length;
        var end = html.IndexOf("</" + player.Groups[1].Value, from, StringComparison.OrdinalIgnoreCase);
        var options = InlineOptions().Match(html[from..(end < 0 ? html.Length : end)]);
        if (!options.Success) return false;
        try
        {
            return JsonNode.Parse(options.Groups[1].Value) is JsonObject o && (o["adPlan"] is not null || o["adPlanSrc"] is not null);
        }
        catch (JsonException) { return false; }
    }

    /// <summary>
    /// The video's length in seconds when the page says it: the <c>duration</c> (ISO 8601) of the JSON-LD <c>VideoObject</c>
    /// for the same file. Null otherwise; the Ads Server then uses the rules for a video of unknown length.
    /// </summary>
    private static double? Duration(string html, string tag)
    {
        if (Source().Match(tag) is not { Success: true } src) return null;
        var wanted = PageInjection.PathOf(WebUtility.HtmlDecode(src.Groups[1].Value));
        foreach (Match script in PageInjection.LdScript().Matches(html))
        {
            JsonNode? root;
            try { root = JsonNode.Parse(script.Groups[1].Value); }
            catch (JsonException) { continue; }
            if (Find(root, wanted, 0) is { } seconds) return seconds;
        }
        return null;
    }

    private static double? Find(JsonNode? node, string wanted, int depth)
    {
        if (depth > 12) return null;
        var children = node switch
        {
            JsonObject o when Text(o["contentUrl"]) is { } url && PageInjection.PathOf(url) == wanted && Seconds(Text(o["duration"])) is { } seconds => [seconds],
            JsonObject o => o.Select(p => Find(p.Value, wanted, depth + 1)),
            JsonArray a => a.Select(n => Find(n, wanted, depth + 1)),
            _ => Enumerable.Empty<double?>()
        };
        return children.FirstOrDefault(s => s is not null);
    }

    private static string? Text(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static double? Seconds(string? iso)
    {
        if (iso is null) return null;
        try { return XmlConvert.ToTimeSpan(iso.Trim()) is { TotalSeconds: > 0 } length ? length.TotalSeconds : null; }
        catch (Exception e) when (e is FormatException or OverflowException) { return null; }
    }

    /// <summary>
    /// Tells every player on the page what the viewer answered in the site's consent tool (IAB TCF v2, <c>__tcfapi</c>), and again
    /// whenever the answer changes: <c>ads</c> is true when Google (vendor 755) may use the device (purpose 1) and serve
    /// basic ads (2, 7, 9 and 10), personalised or not, or when the tool says GDPR does not apply. This is the rule MudTail's
    /// ads plugin runs an auction by. No tool, no answer yet or a failing one: nothing is said, and the player asks Google for
    /// nothing. The script follows the player's own (both are modules, run in page order), so the players are there.
    /// </summary>
    public const string ConsentScript =
        """
        (()=>{
        const say=ads=>document.querySelectorAll('[data-mud~="video"]').forEach(el=>{el.setAttribute('data-consent-ads',String(ads));if(el.mudVideo)el.mudVideo.setConsent({ads})});
        const allowed=t=>{
        if(t.gdprApplies===false)return true;
        const p=t.purpose||{},v=t.vendor||{},c=p.consents||{},l=p.legitimateInterests||{};
        return !!(c[1]&&((v.consents||{})[755]||(v.legitimateInterests||{})[755])&&[2,7,9,10].every(n=>c[n]||l[n]));
        };
        const listen=()=>{try{window.__tcfapi('addEventListener',2,(t,ok)=>{
        if(ok&&t&&(t.gdprApplies===false||t.eventStatus==='tcloaded'||t.eventStatus==='useractioncomplete'))say(allowed(t));
        })}catch{}};
        if(typeof window.__tcfapi==='function'){listen();return}
        let tries=0;
        const timer=setInterval(()=>{const there=typeof window.__tcfapi==='function';if(there||++tries>=240)clearInterval(timer);if(there)listen()},250);
        })();
        """;

    /// <summary>A player's start tag (quoted values may hold <c>&gt;</c>).</summary>
    [GeneratedRegex("""<([a-z][a-z0-9-]*)(?=\s)(?>[^>"']|"[^"]*"|'[^']*')*?\sdata-mud="video"(?>[^>"']|"[^"]*"|'[^']*')*>""", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Player();

    [GeneratedRegex("""\sdata-src="([^"]*)["]""", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Source();

    [GeneratedRegex("""<script\b[^>]*\btype="application/json"[^>]*>(.*?)</script>""", RegexOptions.IgnoreCase | RegexOptions.Singleline, matchTimeoutMilliseconds: 1000)]
    private static partial Regex InlineOptions();
}
