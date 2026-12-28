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
    private const string StoragePublic = "/api/storage/public/";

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

    /// <summary>The most redirects followed to the gateway (a picture's address may be moved once or twice).</summary>
    private const int MaxRedirects = 3;

    public async Task<AdsReply?> ForwardAsync(AdsForward forward, CancellationToken ct)
    {
        if (!AdsForward.IsAllowed(forward.Path)) throw new ArgumentException("Not a path Site forwards.", nameof(forward));
        var settings = options.CurrentValue;
        var method = new HttpMethod(forward.Method);
        var response = await http.SendAsync(settings, tenant.Required.Id, Ads, method, Root + forward.Path + forward.Query, forward.Headers, forward.Body, ct);
        try
        {
            // A redirect is never followed to another host: only a GET (the picture) to the gateway's own origin. The one passed on
            // to the reader is Storage's, to the store that holds the picture.
            for (var hops = 0; IsRedirect(response.StatusCode); hops++)
            {
                var next = hops < MaxRedirects && method == HttpMethod.Get ? SameOrigin(settings, response) : null;
                if (next is null) return StoreAddress(forward, settings, response) is { } store
                    ? new AdsReply(302, null, [], response.Headers.CacheControl?.ToString() ?? "no-store", null) { Location = store }
                    : new AdsReply(502, null, [], null, null);
                response.Dispose();
                response = await http.SendAsync(settings, tenant.Required.Id, Ads, method, next.AbsoluteUri, forward.Headers, null, ct);
            }
            if (response.StatusCode == HttpStatusCode.Unauthorized) return null;
            if (response.StatusCode == HttpStatusCode.NotFound && !IsProblem(response)) return null;
            if ((int)response.StatusCode >= 500) throw Failure(response);
            return new AdsReply((int)response.StatusCode, response.Content.Headers.ContentType?.ToString(),
                await response.Content.ReadAsByteArrayAsync(ct), response.Headers.CacheControl?.ToString(),
                response.Headers.Vary.Count > 0 ? string.Join(", ", response.Headers.Vary) : null);
        }
        finally
        {
            response.Dispose();
        }
    }

    /// <summary>
    /// The address of a picture's file outside the gateway, when Storage's public address (on the gateway) is what redirects there;
    /// otherwise null. The Ads Server's own redirect to another host is not one.
    /// </summary>
    private static string? StoreAddress(AdsForward forward, SiteOptions settings, HttpResponseMessage response)
    {
        if (!forward.Path.StartsWith("media/", StringComparison.Ordinal) || SameOrigin(settings, response) is not null) return null;
        if (response.RequestMessage?.RequestUri is not { } from || !from.AbsolutePath.StartsWith(StoragePublic, StringComparison.Ordinal)) return null;
        if (response.Headers.Location is not { IsAbsoluteUri: true } target) return null;
        return target.Scheme is "http" or "https" && target.UserInfo.Length == 0 ? target.AbsoluteUri : null;
    }

    private static bool IsRedirect(HttpStatusCode status) => (int)status is >= 300 and < 400 && status != HttpStatusCode.NotModified;

    /// <summary>The redirect's target when it is on the gateway's own origin (scheme, host, port; no user info); otherwise null.</summary>
    private static Uri? SameOrigin(SiteOptions settings, HttpResponseMessage response)
    {
        if (response.Headers.Location is not { } location || response.RequestMessage?.RequestUri is not { } from) return null;
        if (!Uri.TryCreate(settings.ApiBaseUrl.TrimEnd('/') + "/", UriKind.Absolute, out var gateway)) return null;
        var target = location.IsAbsoluteUri ? location : new Uri(from, location);
        return target.UserInfo.Length == 0 && target.Scheme == gateway.Scheme
               && string.Equals(target.Host, gateway.Host, StringComparison.OrdinalIgnoreCase) && target.Port == gateway.Port
            ? target : null;
    }

    private Task<HttpResponseMessage> SendAsync(string url, CancellationToken ct) =>
        http.SendAsync(options.CurrentValue, tenant.Required.Id, Ads, url, ct);

    private static bool IsProblem(HttpResponseMessage response) =>
        response.Content.Headers.ContentType?.MediaType == "application/problem+json";

    private static SiteSourceException Failure(HttpResponseMessage response) =>
        new($"{Ads} answered {(int)response.StatusCode} for {response.RequestMessage?.RequestUri?.AbsolutePath}.");
}
