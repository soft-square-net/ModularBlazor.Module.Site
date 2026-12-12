using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Modules.Site.UseCases;
using soft.square.net.WebApi.Modules.Site.UseCases.Audience;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;

namespace soft.square.net.WebApi.Modules.Site.Web;

/// <summary>
/// The calls the newsletter pages' script makes, answered from the site's own origin: <c>POST /_audience/subscribe</c>,
/// <c>GET /_audience/confirm?token=</c>, <c>POST /_audience/unsubscribe?token=</c>, <c>POST /_audience/withdraw-ad-id?token=</c>.
/// Each goes to the tenant's Audience service with the reader's address in <c>Site:Audience:ClientIpHeader</c> (the address the
/// gateway saw: the last <c>X-Forwarded-For</c> entry, else the connection's) and nothing else of the reader's request: no
/// cookies, no other headers. The answer is kept as is and never cached. Off (<c>Site:Audience:Enabled</c>) or no service: 404;
/// a service that fails: 503. Nothing is logged here, so no email or token reaches a log.
/// </summary>
public static class AudienceProxy
{
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet("/web/_audience/confirm", (HttpContext http, IAudienceSource source, IOptionsMonitor<SiteOptions> options, CancellationToken ct) =>
                ForwardAsync(http, source, options, AudienceForward.Confirm, HttpMethods.Get, true, null, ct))
            .AllowAnonymous().ExcludeFromDescription();
        foreach (var path in new[] { AudienceForward.Unsubscribe, AudienceForward.WithdrawAdId })
            app.MapPost("/web/_audience/" + path, (HttpContext http, IAudienceSource source, IOptionsMonitor<SiteOptions> options, CancellationToken ct) =>
                    ForwardAsync(http, source, options, path, HttpMethods.Post, true, null, ct))
                .AllowAnonymous().ExcludeFromDescription();
        app.MapPost("/web/_audience/subscribe", async (HttpContext http, IAudienceSource source, IOptionsMonitor<SiteOptions> options, CancellationToken ct) =>
            {
                if (http.Request.ContentLength is > AudienceForward.MaxBodyBytes) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
                using var buffer = new MemoryStream();
                var chunk = new byte[1024];
                int read;
                while ((read = await http.Request.Body.ReadAsync(chunk, ct)) > 0)
                {
                    if (buffer.Length + read > AudienceForward.MaxBodyBytes) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
                    buffer.Write(chunk, 0, read);
                }
                return await ForwardAsync(http, source, options, AudienceForward.Subscribe, HttpMethods.Post, false, buffer.ToArray(), ct);
            })
            .AllowAnonymous().ExcludeFromDescription();
    }

    private static async Task<IResult> ForwardAsync(HttpContext http, IAudienceSource source, IOptionsMonitor<SiteOptions> options,
        string path, string method, bool needsToken, byte[]? body, CancellationToken ct)
    {
        var o = options.CurrentValue.Audience;
        if (!o.Enabled) return Results.NotFound();
        string? token = null;
        if (needsToken)
        {
            token = http.Request.Query["token"].FirstOrDefault();
            if (!UseCases.Pages.AudiencePages.IsToken(token)) return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "The link is not valid.");
        }
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (o.ClientIpHeader is { Length: > 0 } name && ClientAddress(http) is { } address) headers[name] = address;
        AudienceReply? reply;
        try
        {
            reply = await source.ForwardAsync(new AudienceForward(method, path, token, headers, body), ct);
        }
        catch (SiteSourceException)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
        return reply is null ? Results.NotFound() : new ForwardedResult(reply);
    }

    /// <summary>The reader's address as the gateway saw it: its entry in <c>X-Forwarded-For</c> (the last one), else the connection's.</summary>
    private static string? ClientAddress(HttpContext http)
    {
        var forwarded = http.Request.Headers["X-Forwarded-For"].LastOrDefault()?.Split(',')[^1].Trim();
        var address = forwarded is { Length: > 0 and <= 64 } && System.Net.IPAddress.TryParse(forwarded, out var ip) ? ip.ToString()
            : http.Connection.RemoteIpAddress?.ToString();
        return address;
    }

    private sealed class ForwardedResult(AudienceReply reply) : IResult
    {
        public async Task ExecuteAsync(HttpContext http)
        {
            var response = http.Response;
            response.StatusCode = reply.Status;
            response.Headers.XContentTypeOptions = "nosniff";
            response.Headers.CacheControl = "no-store";
            if (reply.Body.Length == 0 || reply.ContentType is null) return;
            response.ContentType = reply.ContentType;
            response.ContentLength = reply.Body.Length;
            await response.Body.WriteAsync(reply.Body, http.RequestAborted);
        }
    }
}
