using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Site.UseCases;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;
using soft.square.net.WebApi.Modules.Site.UseCases.Templates;

namespace soft.square.net.WebApi.Modules.Site.Infrastructure.Http;

/// <summary>
/// <see cref="ISiteTemplatesSource"/> over the SiteTemplates module's anonymous <c>/api/sitetemplates/public/…</c>,
/// through the gateway with the tenant in <c>X-Tenant</c> (scoped). "No template" and "no menu" are a 404 problem document; a 404 without
/// one, or a 401, means the module is not active for the tenant.
/// </summary>
public sealed class SiteTemplatesSiteSource(SiteHttpClient http, ITenantContext tenant, IOptionsMonitor<SiteOptions> options)
    : ISiteTemplatesSource
{
    private const string Module = "SiteTemplates";

    public Task<PageLayout?> GetPageAsync(string kind, string language, CancellationToken ct) =>
        GetAsync($"page?kind={Uri.EscapeDataString(kind)}&lang={Uri.EscapeDataString(language)}", PageLayout.None, PageLayout.Parse, ct);

    public Task<SiteMenu?> GetMenuAsync(string language, CancellationToken ct) =>
        GetAsync($"menu?lang={Uri.EscapeDataString(language)}", SiteMenu.None, SiteMenu.Parse, ct);

    private async Task<T?> GetAsync<T>(string path, T none, Func<string, T> parse, CancellationToken ct) where T : class
    {
        var url = "api/sitetemplates/public/" + path;
        using var response = await http.SendAsync(options.CurrentValue, tenant.Required.Id, Module, url, ct);
        if (response.StatusCode == HttpStatusCode.Unauthorized) return null;
        if (response.StatusCode == HttpStatusCode.NotFound)
            return response.Content.Headers.ContentType?.MediaType == "application/problem+json" ? none : null;
        if (response.StatusCode != HttpStatusCode.OK)
            throw new SiteSourceException($"{Module} answered {(int)response.StatusCode} for {response.RequestMessage?.RequestUri?.AbsolutePath}.");
        try
        {
            return parse(await response.Content.ReadAsStringAsync(ct));
        }
        catch (JsonException e) { throw new SiteSourceException($"{Module} answered something that is not the expected JSON.", e); }
    }
}
