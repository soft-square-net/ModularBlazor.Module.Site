using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Modules.Site.UseCases;
using soft.square.net.WebApi.Modules.Site.UseCases.ModulePages;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Site.UseCases.Pages;

namespace soft.square.net.WebApi.Modules.Site.Web;

/// <summary>
/// <c>POST /web/{**path}</c>: a form posted to a module's page (<c>Site:ModulePages:{key}:AcceptForms</c>). Only a plain
/// <c>application/x-www-form-urlencoded</c> form of at most 16 KB and 30 fields, sent from the site's own pages (a browser's <c>Origin</c> or
/// <c>Sec-Fetch-Site</c> that names another site is refused). Site forwards the fields and nothing of the request: no cookies, no headers, no
/// address. The answer is the module's page, never cached and never indexed. Without <c>AcceptForms</c> the address is a 404.
/// </summary>
public static class ModulePagePost
{
    public const int MaxBodyBytes = 16 * 1024;

    public static void Map(IEndpointRouteBuilder app) =>
        app.MapPost("/web/{**path}", HandleAsync).AllowAnonymous().ExcludeFromDescription();

    private static async Task<IResult> HandleAsync(HttpContext http, SitePages pages, ITenantContext tenant, IOptionsMonitor<SiteOptions> options,
        CancellationToken ct, string? path = null)
    {
        var host = SiteBaseUrl.RequestHost(http.Request);
        if (!IsSameSite(http.Request.Headers.Origin.ToString(), http.Request.Headers["Sec-Fetch-Site"].ToString(), host))
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        if (!http.Request.HasFormContentType || !(http.Request.ContentType ?? "").StartsWith("application/x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase))
            return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
        if (http.Request.ContentLength is null or > MaxBodyBytes) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);

        var form = await http.Request.ReadFormAsync(ct);
        var fields = Fields(form.Select(f => new KeyValuePair<string, string>(f.Key, f.Value.ToString())));
        if (fields is null) return Results.StatusCode(StatusCodes.Status400BadRequest);

        var request = new SiteRequest(path ?? "", AcceptLanguage: http.Request.Headers.AcceptLanguage.ToString(),
            BaseUrl: SiteBaseUrl.Of(options.CurrentValue.PublicBaseUrl, tenant.Required, http.Request))
        {
            Host = host,
            Scheme = SiteBaseUrl.RequestScheme(http.Request),
            SiteName = tenant.Required.Name
        };
        return new PublicResult(await pages.PostAsync(request, fields, ct), 0);
    }

    /// <summary>
    /// True when the post comes from the site's own pages: <c>Sec-Fetch-Site</c> is absent or <c>same-origin</c>, and an <c>Origin</c>, when
    /// sent, is the request's host. A browser sends one of them with every cross-site post; a plain HTTP client sends neither, and holds no
    /// reader's session to abuse (the pages are anonymous).
    /// </summary>
    public static bool IsSameSite(string origin, string secFetchSite, string? requestHost)
    {
        if (secFetchSite.Length > 0 && !secFetchSite.Equals("same-origin", StringComparison.OrdinalIgnoreCase)) return false;
        if (origin.Length == 0) return true;
        if (requestHost is null || !Uri.TryCreate(origin, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) return false;
        var asked = requestHost.EndsWith(":443", StringComparison.Ordinal) || requestHost.EndsWith(":80", StringComparison.Ordinal) ? requestHost[..requestHost.LastIndexOf(':')] : requestHost;
        return string.Equals(uri.Authority, asked, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The fields to forward, or null when there are too many or one is too long (nothing is cut: the post is refused).</summary>
    public static Dictionary<string, string>? Fields(IEnumerable<KeyValuePair<string, string>> posted)
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, value) in posted)
        {
            if (name.Length is 0 or > ModulePage.MaxFieldName || value.Length > ModulePage.MaxFieldValue || fields.Count >= ModulePage.MaxFields) return null;
            if (name.Any(char.IsControl) || value.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t'))) return null;
            fields[name] = value;
        }
        return fields;
    }
}
