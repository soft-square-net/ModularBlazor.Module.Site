using soft.square.net.WebApi.Modules.Site.UseCases.Sources;

namespace soft.square.net.WebApi.Modules.Site.UseCases.Pages;

/// <summary>
/// Which view of a designed page a browser gets (dynamic serving: one address for every device). The client hint
/// <c>Sec-CH-UA-Mobile</c> says phone or not; the user agent tells a tablet from a desktop, and stands in for the hint
/// where it is absent. Nothing known: Desktop.
/// </summary>
public static class DeviceViews
{
    /// <summary>The request headers the choice depends on (<c>Vary</c>).</summary>
    public const string Vary = "Sec-CH-UA-Mobile, User-Agent";

    /// <summary>The hint to ask browsers for (<c>Accept-CH</c>).</summary>
    public const string AcceptClientHints = "Sec-CH-UA-Mobile";

    /// <param name="mobileHint">The <c>Sec-CH-UA-Mobile</c> header: <c>?1</c> or <c>?0</c>; null when absent.</param>
    public static SiteView Pick(string? mobileHint, string? userAgent)
    {
        var hint = mobileHint?.Trim();
        if (hint == "?1") return SiteView.Mobile;
        var ua = userAgent ?? "";
        if (IsTablet(ua)) return SiteView.Tablet;
        // Without the hint (and not a tablet), a phone's user agent says so.
        if (hint != "?0" && IsPhone(ua)) return SiteView.Mobile;
        return SiteView.Desktop;
    }

    private static bool IsTablet(string ua) =>
        Has(ua, "iPad") || Has(ua, "Tablet") || Has(ua, "Kindle") || Has(ua, "Silk/") || Has(ua, "PlayBook")
        // An Android tablet's user agent has no "Mobile" token.
        || (Has(ua, "Android") && !Has(ua, "Mobile"));

    private static bool IsPhone(string ua) =>
        Has(ua, "iPhone") || Has(ua, "iPod") || Has(ua, "Mobi") || Has(ua, "Windows Phone") || Has(ua, "BlackBerry");

    private static bool Has(string ua, string token) => ua.Contains(token, StringComparison.OrdinalIgnoreCase);
}
