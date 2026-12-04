using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Site.UseCases.Pages;

namespace soft.square.net.WebApi.Modules.Site.Web;

/// <summary>
/// GET and HEAD <c>/web/{**path}</c>: what the public site answers at <c>/{path}</c>. Anonymous; the tenant comes from
/// the host name (or the <c>X-Tenant</c> header).
/// </summary>
public static class PublicPage
{
    public static void Map(IEndpointRouteBuilder app) =>
        app.MapMethods("/web/{**path}", [HttpMethods.Get, HttpMethods.Head], HandleAsync)
            .AllowAnonymous() // readers are not signed in
            .ExcludeFromDescription(); // web pages, not an API: no client is generated for them

    private static async Task<IResult> HandleAsync(HttpContext http, SitePages pages, ITenantContext tenant,
        IOptionsMonitor<SiteOptions> options, CancellationToken ct, string? path = null)
    {
        // The route value is decoded (except %2F, which stays as it is and matches no address).
        var query = http.Request.QueryString.HasValue ? http.Request.QueryString.Value![1..] : null;
        var request = new SiteRequest(path ?? "",
            http.Request.Query["lang"] is [{ } lang] ? lang : null,
            http.Request.Headers.AcceptLanguage.ToString(),
            SiteBaseUrl.Of(options.CurrentValue.PublicBaseUrl, tenant.Required, http.Request),
            http.Request.Query["format"] is [{ } format] ? format : null)
        {
            Host = SiteBaseUrl.RequestHost(http.Request),
            Scheme = SiteBaseUrl.RequestScheme(http.Request),
            Query = query is { Length: > 0 and <= 2048 } && !query.Any(char.IsControl) ? query : null,
            Page = http.Request.Query["page"] is [{ } pageNumber] ? pageNumber : http.Request.Query.ContainsKey("page") ? "" : null,
            SiteName = tenant.Required.Name
        };
        var page = await pages.GetAsync(request, ct);
        return new PublicResult(page, options.CurrentValue.BrowserCacheSeconds);
    }
}

/// <summary>A <see cref="SiteResponse"/> as HTTP: its status, caching and security headers, and an ETag for a page.</summary>
public sealed class PublicResult(SiteResponse page, int browserCacheSeconds) : IResult
{
    public async Task ExecuteAsync(HttpContext http)
    {
        var response = http.Response;
        var headers = response.Headers;
        response.StatusCode = page.Status;
        headers.XContentTypeOptions = "nosniff";
        headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
        if (page.ContentSecurityPolicy is { } csp) headers.ContentSecurityPolicy = csp;
        if (page.VariesByLanguage) headers.Vary = "Accept-Language";
        if (page.NoIndex) headers["X-Robots-Tag"] = "noindex";
        headers.CacheControl = page.CacheControl ?? page.Caching switch
        {
            SiteCaching.Immutable => "public, max-age=31536000, immutable",
            SiteCaching.Page when browserCacheSeconds > 0 => $"public, max-age={browserCacheSeconds}",
            SiteCaching.Page => "public, max-age=0, must-revalidate",
            SiteCaching.Revalidate => "no-cache",
            _ => "no-store"
        };
        if (page.Status == StatusCodes.Status503ServiceUnavailable) headers.RetryAfter = "30";
        if (page.Location is { } location) headers.Location = location;
        if (page.ContentType is null) return;

        var body = Encoding.UTF8.GetBytes(page.Body);
        if (page.Status == StatusCodes.Status200OK)
        {
            var etag = $"\"{Convert.ToHexString(SHA256.HashData(body), 0, 16)}\"";
            headers.ETag = etag;
            if (Matches(http.Request.Headers.IfNoneMatch, etag))
            {
                response.StatusCode = StatusCodes.Status304NotModified;
                return;
            }
        }
        response.ContentType = page.ContentType;
        response.ContentLength = body.Length;
        if (!HttpMethods.IsHead(http.Request.Method)) await response.Body.WriteAsync(body, http.RequestAborted);
    }

    private static bool Matches(IEnumerable<string?> ifNoneMatch, string etag) =>
        ifNoneMatch.SelectMany(v => (v ?? "").Split(',')).Select(v => v.Trim()).Any(v => v == etag || v == "W/" + etag);
}
