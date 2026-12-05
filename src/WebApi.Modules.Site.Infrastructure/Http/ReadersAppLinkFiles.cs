using System.Net;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Modules.Site.UseCases;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;

namespace soft.square.net.WebApi.Modules.Site.Infrastructure.Http;

/// <summary>
/// <see cref="IAppLinkFiles"/> over the Readers service's public <c>/.well-known/…</c>: anonymous, with the site's host in
/// <c>X-Readers-Site</c> (Readers finds the tenant by its host, so nothing else is sent).
/// </summary>
public sealed class ReadersAppLinkFiles(SiteHttpClient http, IOptionsMonitor<SiteOptions> options) : IAppLinkFiles
{
    private const string Readers = "The Readers service";
    public const string SiteHeader = "X-Readers-Site";

    public async Task<AppLinkFile?> GetAsync(string host, string file, CancellationToken ct)
    {
        var configured = options.CurrentValue.ReadersApiUrl;
        if (string.IsNullOrWhiteSpace(configured)) return null;
        if (!Uri.TryCreate(configured.TrimEnd('/') + "/", UriKind.Absolute, out var baseUrl) || baseUrl.Scheme is not ("http" or "https"))
            throw new SiteSourceException("Site:ReadersApiUrl is not an http(s) address.");

        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(baseUrl, ".well-known/" + Uri.EscapeDataString(file)));
        request.Headers.Add(SiteHeader, host);
        HttpResponseMessage response;
        try
        {
            response = await http.Client.SendAsync(request, HttpCompletionOption.ResponseContentRead, ct);
        }
        catch (Exception e) when (e is HttpRequestException || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            throw new SiteSourceException($"{Readers} could not be reached.", e);
        }
        using (response)
        {
            return response.StatusCode == HttpStatusCode.OK
                ? new AppLinkFile(200, response.Content.Headers.ContentType?.ToString(), await response.Content.ReadAsStringAsync(ct),
                    response.Headers.CacheControl?.ToString())
                : new AppLinkFile((int)response.StatusCode, null, "", null);
        }
    }
}
