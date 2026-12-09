using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Site.UseCases;
using soft.square.net.WebApi.Modules.Site.UseCases.Audience;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;

namespace soft.square.net.WebApi.Modules.Site.Infrastructure.Http;

/// <summary>
/// The Audience service's public API through the gateway (<c>api/audience/public/…</c>, anonymous, <c>X-Tenant</c>). Nothing
/// is cached: a sign-up and a confirmation are never repeated for a reader, and the wording is read for each page. The
/// reader's email and token are never logged here.
/// </summary>
public sealed class AudienceSiteSource(SiteHttpClient http, ITenantContext tenant, IOptionsMonitor<SiteOptions> options) : IAudienceSource
{
    private const string Audience = "The Audience service";
    private const string Root = "api/audience/public/";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed record WordingWire(string? Version, string? Language, string? Newsletter, string? AdId);

    public async Task<AudienceWording?> GetWordingAsync(string language, CancellationToken ct)
    {
        using var response = await http.SendAsync(options.CurrentValue, tenant.Required.Id, Audience,
            Root + "wording?lang=" + Uri.EscapeDataString(language), ct);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.NotFound) return null;
        if (response.StatusCode != HttpStatusCode.OK) throw Failure(response);
        try
        {
            var wire = await response.Content.ReadFromJsonAsync<WordingWire>(Json, ct);
            return wire is { Version.Length: > 0, Newsletter.Length: > 0, AdId.Length: > 0 }
                ? new AudienceWording(wire.Version, wire.Language ?? language, wire.Newsletter, wire.AdId)
                : throw new SiteSourceException($"{Audience} answered a wording without its texts.");
        }
        catch (JsonException e) { throw new SiteSourceException($"{Audience} answered something that is not the expected JSON.", e); }
    }

    public async Task<AudienceReply?> ForwardAsync(AudienceForward forward, CancellationToken ct)
    {
        if (!AudienceForward.Paths.Contains(forward.Path)) throw new ArgumentException("Not a path Site forwards.", nameof(forward));
        var url = Root + forward.Path + (forward.Token is { } token ? "?token=" + Uri.EscapeDataString(token) : "");
        using var response = await http.SendAsync(options.CurrentValue, tenant.Required.Id, Audience, new HttpMethod(forward.Method),
            url, forward.Headers, forward.Body, ct);
        if (response.StatusCode == HttpStatusCode.Unauthorized) return null;
        if (response.StatusCode == HttpStatusCode.NotFound && response.Content.Headers.ContentType?.MediaType != "application/problem+json") return null;
        if ((int)response.StatusCode >= 500 && response.StatusCode != HttpStatusCode.ServiceUnavailable) throw Failure(response);
        return new AudienceReply((int)response.StatusCode, response.Content.Headers.ContentType?.ToString(),
            await response.Content.ReadAsByteArrayAsync(ct));
    }

    private static SiteSourceException Failure(HttpResponseMessage response) =>
        new($"{Audience} answered {(int)response.StatusCode} for {response.RequestMessage?.RequestUri?.AbsolutePath}.");
}
