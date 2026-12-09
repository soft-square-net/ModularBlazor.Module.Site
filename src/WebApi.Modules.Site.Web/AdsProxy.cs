using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Modules.Site.UseCases;
using soft.square.net.WebApi.Modules.Site.UseCases.Ads;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;

namespace soft.square.net.WebApi.Modules.Site.Web;

/// <summary>
/// The calls the page's header-bidding script makes, answered from the site's own origin (the page's CSP and cookies stay
/// on one host, and the tenant comes from the host name): <c>/_ads/floors</c> and <c>/_ads/currency.json</c> (GET) and
/// <c>/_ads/analytics</c> (POST). Each goes to the tenant's Ads Server with the CDN's country header; the answer's own
/// <c>Cache-Control</c> and <c>Vary</c> are kept. No Ads Server, or ads off for the site: 404. A failing one: 503.
/// </summary>
public static class AdsProxy
{
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet("/web/_ads/floors", (HttpContext http, IAdsSource ads, IOptionsMonitor<SiteOptions> options, CancellationToken ct) =>
                ForwardAsync(http, ads, options, AdsForward.Floors, HttpMethods.Get, null, ct))
            .AllowAnonymous().ExcludeFromDescription();
        app.MapGet("/web/_ads/currency.json", (HttpContext http, IAdsSource ads, IOptionsMonitor<SiteOptions> options, CancellationToken ct) =>
                ForwardAsync(http, ads, options, AdsForward.Currency, HttpMethods.Get, null, ct))
            .AllowAnonymous().ExcludeFromDescription();
        app.MapPost("/web/_ads/analytics", async (HttpContext http, IAdsSource ads, IOptionsMonitor<SiteOptions> options, CancellationToken ct) =>
            {
                if (http.Request.ContentLength is > AdsForward.MaxBodyBytes) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
                using var buffer = new MemoryStream();
                var chunk = new byte[1024];
                int read;
                while ((read = await http.Request.Body.ReadAsync(chunk, ct)) > 0)
                {
                    if (buffer.Length + read > AdsForward.MaxBodyBytes) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
                    buffer.Write(chunk, 0, read);
                }
                return await ForwardAsync(http, ads, options, AdsForward.Analytics, HttpMethods.Post, buffer.ToArray(), ct);
            })
            .AllowAnonymous().ExcludeFromDescription();
    }

    private static async Task<IResult> ForwardAsync(HttpContext http, IAdsSource ads, IOptionsMonitor<SiteOptions> options, string path,
        string method, byte[]? body, CancellationToken ct)
    {
        if (!options.CurrentValue.Ads.Enabled) return Results.NotFound();
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in options.CurrentValue.Ads.ForwardHeaders)
            if (http.Request.Headers[name].FirstOrDefault() is { Length: > 0 and <= 64 } value && !value.Any(char.IsControl)) headers[name] = value;
        AdsReply? reply;
        try
        {
            reply = await ads.ForwardAsync(new AdsForward(method, path, headers, body), ct);
        }
        catch (SiteSourceException)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
        if (reply is null) return Results.NotFound();
        return new ForwardedResult(reply);
    }

    private sealed class ForwardedResult(AdsReply reply) : IResult
    {
        public async Task ExecuteAsync(HttpContext http)
        {
            var response = http.Response;
            response.StatusCode = reply.Status;
            response.Headers.XContentTypeOptions = "nosniff";
            if (reply.CacheControl is { } cache) response.Headers.CacheControl = cache;
            if (reply.Vary is { } vary) response.Headers.Vary = vary;
            if (reply.Body.Length == 0 || reply.ContentType is null) return;
            response.ContentType = reply.ContentType;
            response.ContentLength = reply.Body.Length;
            await response.Body.WriteAsync(reply.Body, http.RequestAborted);
        }
    }
}
