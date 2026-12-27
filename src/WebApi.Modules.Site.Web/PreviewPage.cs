using soft.square.net.WebApi.Modules.Site.UseCases.Sources;

namespace soft.square.net.WebApi.Modules.Site.Web;

/// <summary>
/// <c>GET /web/preview/{secret}</c>, which the site serves at <c>/preview/{secret}</c>: a post's working copy for someone with a
/// preview link from Content. Anonymous; the tenant comes from the host name. The secret is asked about only when it looks like
/// one (48 lowercase hex characters); an unknown, ended or revoked one is a plain 404. Never cached, never indexed, no referrer.
/// A Content that cannot be reached: 503.
/// </summary>
public static class PreviewPage
{
    public static void Map(IEndpointRouteBuilder app) =>
        app.MapGet("/web/preview/{token}", HandleAsync).AllowAnonymous().ExcludeFromDescription();

    public static async Task<IResult> HandleAsync(string token, HttpContext http, ISitePreviewSource source, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "private, no-store";
        http.Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
        http.Response.Headers["Referrer-Policy"] = "no-referrer";
        if (!ISitePreviewSource.Looks(token)) return Results.NotFound();
        try
        {
            var html = await source.GetPreviewAsync(token, ct);
            return html is null ? Results.NotFound() : Results.Content(html, "text/html; charset=utf-8");
        }
        catch (SiteSourceException)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
    }
}
