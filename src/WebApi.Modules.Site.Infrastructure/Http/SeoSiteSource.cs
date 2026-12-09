using System.Globalization;
using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Site.UseCases;
using soft.square.net.WebApi.Modules.Site.UseCases.Seo;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;

namespace soft.square.net.WebApi.Modules.Site.Infrastructure.Http;

/// <summary>
/// <see cref="ISiteSeo"/> over Module.Seo's anonymous <c>/api/seo/site/…</c>, through the gateway with the tenant in
/// <c>X-Tenant</c> (scoped). Module.Seo's own "not found" is a problem document; a 404 without one, or a 401 (its routes
/// are anonymous, and the platform answers an unmapped <c>/api</c> route with its authentication challenge), means nothing
/// is mapped at the route: Module.Seo is not active for the tenant.
/// </summary>
public sealed class SeoSiteSource(SiteHttpClient http, ITenantContext tenant, IOptionsMonitor<SiteOptions> options) : ISiteSeo
{
    private const string Seo = "Module.Seo";
    private const string Root = "api/seo/site/";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed record SettingsWire(int Version, bool Indexable, bool Amp, string? PrimaryHost, Dictionary<string, string>? Hosts,
        List<string>? Languages, string? TagPrefix, int ThinTagThreshold, bool LlmsTxt);

    private sealed record RedirectsWire(List<SeoRedirect>? Items);

    private sealed record ProfileWire(string? Name, string? AlternateName, SeoImage? Logo, List<string>? SameAs);

    private sealed record HeadWire(string? Title, string? Description, bool Noindex, string? NoindexReason);

    public async Task<SeoSettings?> GetSettingsAsync(CancellationToken ct)
    {
        if (await ReadAsync<SettingsWire>(Root + "settings.json", ct) is not { } answer) return null;
        return new SeoSettings(answer.Version, answer.Indexable, answer.Amp, answer.PrimaryHost,
            answer.Hosts ?? [], answer.Languages ?? [], answer.TagPrefix, answer.ThinTagThreshold, answer.LlmsTxt);
    }

    public async Task<IReadOnlyList<SeoRedirect>> GetRedirectsAsync(CancellationToken ct) =>
        (await ReadAsync<RedirectsWire>(Root + "redirects.json", ct))?.Items ?? [];

    public async Task<SeoHead?> GetHeadAsync(SeoHeadQuery query, CancellationToken ct)
    {
        var url = $"{Root}head.json?page={Uri.EscapeDataString(query.Page)}&language={Uri.EscapeDataString(query.Language)}"
                  + $"&pageNumber={query.PageNumber.ToString(CultureInfo.InvariantCulture)}"
                  + Parameter("name", query.Name) + Parameter("description", query.Description) + Parameter("concept", query.Concept);
        return await ReadAsync<HeadWire>(url, ct) is { Title.Length: > 0 } head
            ? new SeoHead(head.Title!, head.Description, head.Noindex, head.NoindexReason)
            : null;
    }

    public async Task<SeoProfile?> GetProfileAsync(string language, CancellationToken ct) =>
        await ReadAsync<ProfileWire>($"{Root}profile.json?language={Uri.EscapeDataString(language)}", ct) is { } p
            ? new SeoProfile(p.Name, p.AlternateName, p.Logo, p.SameAs)
            : null;

    public async Task<SeoFile?> GetFileAsync(string path, CancellationToken ct)
    {
        using var response = await SendAsync(Root + string.Join('/', path.Split('/').Select(Uri.EscapeDataString)), ct);
        if (response.StatusCode == HttpStatusCode.Unauthorized) return null;
        if (response.StatusCode == HttpStatusCode.NotFound)
            return IsProblem(response) ? new SeoFile(404, null, "", null) : null;
        if (response.StatusCode == HttpStatusCode.ServiceUnavailable) return new SeoFile(503, null, "", null);
        if (response.StatusCode != HttpStatusCode.OK) throw Failure(response);
        return new SeoFile(200, response.Content.Headers.ContentType?.ToString(), await response.Content.ReadAsStringAsync(ct),
            response.Headers.CacheControl?.ToString());
    }

    private static string Parameter(string name, string? value) =>
        string.IsNullOrEmpty(value) ? "" : $"&{name}={Uri.EscapeDataString(value)}";

    /// <summary>The JSON answer; null for Module.Seo's "not found" and when it is not active.</summary>
    private async Task<T?> ReadAsync<T>(string url, CancellationToken ct) where T : class
    {
        using var response = await SendAsync(url, ct);
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Unauthorized) return null;
        if (response.StatusCode != HttpStatusCode.OK) throw Failure(response);
        try
        {
            return JsonSerializer.Deserialize<T>(await response.Content.ReadAsByteArrayAsync(ct), Json)
                   ?? throw new SiteSourceException($"{Seo} answered nothing.");
        }
        catch (JsonException e) { throw new SiteSourceException($"{Seo} answered something that is not the expected JSON.", e); }
    }

    private Task<HttpResponseMessage> SendAsync(string url, CancellationToken ct) =>
        http.SendAsync(options.CurrentValue, tenant.Required.Id, Seo, url, ct);

    private static bool IsProblem(HttpResponseMessage response) =>
        response.Content.Headers.ContentType?.MediaType == "application/problem+json";

    private static SiteSourceException Failure(HttpResponseMessage response) =>
        new($"{Seo} answered {(int)response.StatusCode} for {response.RequestMessage?.RequestUri?.AbsolutePath}.");
}
