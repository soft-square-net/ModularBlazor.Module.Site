using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Site.UseCases;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;
using soft.square.net.WebApi.Modules.Site.UseCases.Widgets;

namespace soft.square.net.WebApi.Modules.Site.Infrastructure.Http;

/// <summary>
/// <see cref="IWidgetsSource"/> over the Widgets module's anonymous <c>/api/widgets/public/page</c>, through the gateway with
/// the tenant in <c>X-Tenant</c> (scoped). "No widgets for this page" is a 404 problem document; a 404 without one, or a 401
/// (the platform's answer for an <c>/api</c> route nothing is mapped at), means the module is not active for the tenant.
/// </summary>
public sealed class WidgetsSiteSource(SiteHttpClient http, ITenantContext tenant, IOptionsMonitor<SiteOptions> options) : IWidgetsSource
{
    private const string Widgets = "The Widgets module";

    public async Task<WidgetsPage?> GetPageAsync(WidgetsQuery query, CancellationToken ct)
    {
        var url = $"api/widgets/public/page?kind={Uri.EscapeDataString(query.Kind)}&lang={Uri.EscapeDataString(query.Language)}"
                  + (string.IsNullOrEmpty(query.PublicId) ? "" : "&post=" + Uri.EscapeDataString(query.PublicId))
                  + (string.IsNullOrEmpty(query.Section) ? "" : "&section=" + Uri.EscapeDataString(query.Section));
        using var response = await http.SendAsync(options.CurrentValue, tenant.Required.Id, Widgets, url, ct);
        if (response.StatusCode == HttpStatusCode.Unauthorized) return null;
        if (response.StatusCode == HttpStatusCode.NotFound)
            return response.Content.Headers.ContentType?.MediaType == "application/problem+json" ? WidgetsPage.None : null;
        if (response.StatusCode != HttpStatusCode.OK)
            throw new SiteSourceException($"{Widgets} answered {(int)response.StatusCode} for {response.RequestMessage?.RequestUri?.AbsolutePath}.");
        try
        {
            return WidgetsPage.Parse(await response.Content.ReadAsStringAsync(ct));
        }
        catch (JsonException e) { throw new SiteSourceException($"{Widgets} answered something that is not the expected JSON.", e); }
    }
}
