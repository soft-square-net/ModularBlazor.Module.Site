using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Site.UseCases;
using soft.square.net.WebApi.Modules.Site.UseCases.Ads;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;

namespace soft.square.net.WebApi.Modules.Site.Infrastructure.Http;

/// <summary>
/// <see cref="IAdsSource"/> over the Ads Server's anonymous <c>/api/ads/public/…</c>, through the gateway with the tenant in
/// <c>X-Tenant</c> (scoped). The Ads Server's "no ads for this page" is a 404 problem document; a 404 without one, or a 401
/// (the platform's answer for an <c>/api</c> route nothing is mapped at), means it is not active for the tenant.
/// </summary>
public sealed class AdsSiteSource(SiteHttpClient http, ITenantContext tenant, IOptionsMonitor<SiteOptions> options) : IAdsSource
{
    private const string Ads = "The Ads Server";
    private const string Root = "api/ads/public/";

    public async Task<AdsPage?> GetPageAsync(AdsPageQuery query, CancellationToken ct)
    {
        var url = $"{Root}page?post={Uri.EscapeDataString(query.PublicId)}"
                  + (string.IsNullOrEmpty(query.Section) ? "" : "&section=" + Uri.EscapeDataString(query.Section))
                  + $"&lang={Uri.EscapeDataString(query.Language)}"
                  + string.Concat((query.Placed ?? []).Select(p => "&placed=" + Uri.EscapeDataString(p)))
                  + string.Concat(query.Tags.Select(t => "&tags=" + Uri.EscapeDataString(t)));
        using var response = await SendAsync(url, ct);
        if (response.StatusCode == HttpStatusCode.Unauthorized) return null;
        if (response.StatusCode == HttpStatusCode.NotFound) return IsProblem(response) ? AdsPage.None : null;
        if (response.StatusCode != HttpStatusCode.OK) throw Failure(response);
        try
        {
            return AdsPage.Parse(await response.Content.ReadAsStringAsync(ct));
        }
        catch (JsonException e) { throw new SiteSourceException($"{Ads} answered something that is not the expected JSON.", e); }
    }

    public async Task<AdsFile?> GetAdsTxtAsync(CancellationToken ct)
    {
        using var response = await SendAsync(Root + "ads.txt", ct);
        if (response.StatusCode == HttpStatusCode.Unauthorized) return null;
        if (response.StatusCode == HttpStatusCode.NotFound)
            return IsProblem(response) ? new AdsFile(404, null, "", null) : null;
        if (response.StatusCode == HttpStatusCode.ServiceUnavailable) return new AdsFile(503, null, "", null);
        if (response.StatusCode != HttpStatusCode.OK) throw Failure(response);
        return new AdsFile(200, response.Content.Headers.ContentType?.ToString(), await response.Content.ReadAsStringAsync(ct),
            response.Headers.CacheControl?.ToString());
    }

    public async Task<AdsReply?> ForwardAsync(AdsForward forward, CancellationToken ct)
    {
        if (!AdsForward.Paths.Contains(forward.Path)) throw new ArgumentException("Not a path Site forwards.", nameof(forward));
        using var response = await http.SendAsync(options.CurrentValue, tenant.Required.Id, Ads, new HttpMethod(forward.Method),
            Root + forward.Path, forward.Headers, forward.Body, ct);
        if (response.StatusCode == HttpStatusCode.Unauthorized) return null;
        if (response.StatusCode == HttpStatusCode.NotFound && !IsProblem(response)) return null;
        if ((int)response.StatusCode >= 500) throw Failure(response);
        return new AdsReply((int)response.StatusCode, response.Content.Headers.ContentType?.ToString(),
            await response.Content.ReadAsByteArrayAsync(ct), response.Headers.CacheControl?.ToString(),
            response.Headers.Vary.Count > 0 ? string.Join(", ", response.Headers.Vary) : null);
    }

    private Task<HttpResponseMessage> SendAsync(string url, CancellationToken ct) =>
        http.SendAsync(options.CurrentValue, tenant.Required.Id, Ads, url, ct);

    private static bool IsProblem(HttpResponseMessage response) =>
        response.Content.Headers.ContentType?.MediaType == "application/problem+json";

    private static SiteSourceException Failure(HttpResponseMessage response) =>
        new($"{Ads} answered {(int)response.StatusCode} for {response.RequestMessage?.RequestUri?.AbsolutePath}.");
}
