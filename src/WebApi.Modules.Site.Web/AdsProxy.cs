using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Modules.Site.UseCases;
using soft.square.net.WebApi.Modules.Site.UseCases.Ads;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;

namespace soft.square.net.WebApi.Modules.Site.Web;

/// <summary>
/// The calls the page's header-bidding script makes, answered from the site's own origin (the page's CSP and cookies stay
/// on one host, and the tenant comes from the host name): <c>/_ads/floors</c> and <c>/_ads/currency.json</c> (GET) and
/// <c>/_ads/analytics</c> (POST), and the house ads: <c>POST /_ads/house</c> (which slots show a house ad), <c>POST /_ads/house-events</c>
/// (the counting beacon; a 204 passes through) and <c>GET /_ads/media/{id}</c> (a house creative's picture; the id is a positive
/// number or the route is not found), and the ads in videos: <c>GET /_ads/plan</c> (a video's ad plan, its known parameters
/// passed on; a 204 is "no ads"; never cached, whatever the answer) and <c>POST /_ads/video-events</c> (the player's report). Each goes to the tenant's Ads Server with the CDN's country header; the answer's status, body
/// (bytes as they are, so a picture is as good as JSON), content type, <c>Cache-Control</c> and <c>Vary</c> are kept (the decision
/// is the Ads Server's <c>private, no-store</c>). A redirect from the Ads Server is followed on the server
/// only to the gateway's own origin; a picture Storage keeps in a store of its own (S3) is a 302 there, and anything else is a 502. Posts are at most 8 KB, the player's report 32 KB (413). No Ads Server, or ads off for the
/// site: 404. A failing one: 503.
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
        app.MapPost("/web/_ads/analytics", (HttpContext http, IAdsSource ads, IOptionsMonitor<SiteOptions> options, CancellationToken ct) =>
                ForwardPostAsync(http, ads, options, AdsForward.Analytics, ct))
            .AllowAnonymous().ExcludeFromDescription();
        app.MapPost("/web/_ads/house", (HttpContext http, IAdsSource ads, IOptionsMonitor<SiteOptions> options, CancellationToken ct) =>
                ForwardPostAsync(http, ads, options, AdsForward.House, ct))
            .AllowAnonymous().ExcludeFromDescription();
        app.MapPost("/web/_ads/house-events", (HttpContext http, IAdsSource ads, IOptionsMonitor<SiteOptions> options, CancellationToken ct) =>
                ForwardPostAsync(http, ads, options, AdsForward.HouseEvents, ct))
            .AllowAnonymous().ExcludeFromDescription();
        app.MapGet("/web/_ads/plan", (HttpContext http, IAdsSource ads, IOptionsMonitor<SiteOptions> options, CancellationToken ct) =>
            {
                // It depends on the viewer's country and on what was shown so far: no cache may keep it, nor a failure.
                http.Response.Headers.CacheControl = "private, no-store";
                return ForwardAsync(http, ads, options, AdsForward.Plan, HttpMethods.Get, null, ct, PlanQuery(http.Request.Query), keepCaching: false);
            })
            .AllowAnonymous().ExcludeFromDescription();
        app.MapPost("/web/_ads/video-events", (HttpContext http, IAdsSource ads, IOptionsMonitor<SiteOptions> options, CancellationToken ct) =>
                ForwardPostAsync(http, ads, options, AdsForward.VideoEvents, ct, AdsForward.MaxVideoEventsBytes))
            .AllowAnonymous().ExcludeFromDescription();
        app.MapGet("/web/_ads/media/{id:int}", (int id, HttpContext http, IAdsSource ads, IOptionsMonitor<SiteOptions> options, CancellationToken ct) =>
                id > 0
                    ? ForwardAsync(http, ads, options, AdsForward.Media(id), HttpMethods.Get, null, ct)
                    : Task.FromResult(Results.NotFound()))
            .AllowAnonymous().ExcludeFromDescription();
    }

    /// <summary>The plan's own parameters, each once and at most 2,048 characters, encoded again.</summary>
    private static string PlanQuery(IQueryCollection query) => QueryString.Create(AdsForward.PlanParameters
        .Select(name => KeyValuePair.Create(name, query[name].FirstOrDefault()))
        .Where(p => p.Value is { Length: > 0 and <= 2048 })).Value ?? "";

    private static async Task<IResult> ForwardPostAsync(HttpContext http, IAdsSource ads, IOptionsMonitor<SiteOptions> options, string path,
        CancellationToken ct, int maxBytes = AdsForward.MaxBodyBytes)
    {
        if (http.Request.ContentLength > maxBytes) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        using var buffer = new MemoryStream();
        var chunk = new byte[1024];
        int read;
        while ((read = await http.Request.Body.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > maxBytes) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            buffer.Write(chunk, 0, read);
        }
        return await ForwardAsync(http, ads, options, path, HttpMethods.Post, buffer.ToArray(), ct);
    }

    private static async Task<IResult> ForwardAsync(HttpContext http, IAdsSource ads, IOptionsMonitor<SiteOptions> options, string path,
        string method, byte[]? body, CancellationToken ct, string query = "", bool keepCaching = true)
    {
        if (!options.CurrentValue.Ads.Enabled) return Results.NotFound();
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in options.CurrentValue.Ads.ForwardHeaders)
            if (http.Request.Headers[name].FirstOrDefault() is { Length: > 0 and <= 64 } value && !value.Any(char.IsControl)) headers[name] = value;
        AdsReply? reply;
        try
        {
            reply = await ads.ForwardAsync(new AdsForward(method, path, headers, body) { Query = query }, ct);
        }
        catch (SiteSourceException)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
        if (reply is null) return Results.NotFound();
        return new ForwardedResult(keepCaching ? reply : reply with { CacheControl = null });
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
            if (reply.Location is { } location) response.Headers.Location = location;
            if (reply.Body.Length == 0 || reply.ContentType is null) return;
            response.ContentType = reply.ContentType;
            response.ContentLength = reply.Body.Length;
            await response.Body.WriteAsync(reply.Body, http.RequestAborted);
        }
    }
}
