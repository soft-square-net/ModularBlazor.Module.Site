using soft.square.net.WebApi.Contracts.Tenancy;

namespace soft.square.net.WebApi.Modules.Site.Web;

/// <summary>The site's absolute address, for the sitemap and robots.txt.</summary>
public static class SiteBaseUrl
{
    /// <summary>
    /// The setting when it is set; else the request's host when it is one of the tenant's (so a made-up host never gets
    /// into a sitemap); else the tenant's first host. Null when none of these gives one.
    /// </summary>
    public static string? Of(string? setting, TenantInfo tenant, HttpRequest request)
    {
        if (!string.IsNullOrWhiteSpace(setting))
        {
            var url = setting.Trim().Replace("{tenant}", Uri.EscapeDataString(tenant.Id), StringComparison.Ordinal).TrimEnd('/');
            return Uri.TryCreate(url, UriKind.Absolute, out var parsed) && parsed.Scheme is "http" or "https" ? url : null;
        }

        // The gateway sets X-Forwarded-Host and X-Forwarded-Proto, overwriting what a client sent.
        var host = First(request.Headers["X-Forwarded-Host"].ToString()) ?? request.Host.Value ?? "";
        var scheme = First(request.Headers["X-Forwarded-Proto"].ToString()) ?? request.Scheme;
        scheme = scheme == "http" ? "http" : "https";

        if (tenant.Hosts.Any(h => string.Equals(h, WithoutPort(host), StringComparison.OrdinalIgnoreCase))
            && Uri.TryCreate($"{scheme}://{host}", UriKind.Absolute, out var requested))
            return requested.GetLeftPart(UriPartial.Authority);

        return tenant.Hosts.Count > 0 && Uri.TryCreate($"https://{tenant.Hosts[0]}", UriKind.Absolute, out var first)
            ? first.GetLeftPart(UriPartial.Authority)
            : null;
    }

    /// <summary>The host name (and port) the reader asked, lower case: the gateway's <c>X-Forwarded-Host</c>, else the request's.</summary>
    public static string? RequestHost(HttpRequest request)
    {
        var host = First(request.Headers["X-Forwarded-Host"].ToString()) ?? request.Host.Value;
        return host is { Length: > 0 and <= 260 } && host.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or ':' or '[' or ']')
            ? host.ToLowerInvariant()
            : null;
    }

    /// <summary><c>http</c> when the reader asked over http (the gateway's <c>X-Forwarded-Proto</c>), else <c>https</c>.</summary>
    public static string RequestScheme(HttpRequest request) =>
        (First(request.Headers["X-Forwarded-Proto"].ToString()) ?? request.Scheme) == "http" ? "http" : "https";

    private static string? First(string header) => header.Length == 0 ? null : header.Split(',')[0].Trim();

    private static string WithoutPort(string host)
    {
        var colon = host.LastIndexOf(':');
        return colon > 0 && !host.EndsWith(']') ? host[..colon] : host;
    }
}
