using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Site.UseCases;
using soft.square.net.WebApi.Modules.Site.UseCases.ModulePages;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;

namespace soft.square.net.WebApi.Modules.Site.Infrastructure.Http;

/// <summary>
/// <see cref="IModulePagesSource"/> over a module's anonymous pages endpoint, through the gateway with the tenant in
/// <c>X-Tenant</c> (scoped). A 404 (no such page, or the module not mapped) and a 401 (the platform's answer for an <c>/api</c>
/// route nothing is mapped at) are "nothing here": null. Anything else but 200 is the module failing.
/// </summary>
public sealed class ModulePagesSiteSource(SiteHttpClient http, ITenantContext tenant, IOptionsMonitor<SiteOptions> options) : IModulePagesSource
{
    public async Task<ModulePage?> GetAsync(ModulePagesOptions module, string language, string folder, string path, string query, int page, CancellationToken ct)
    {
        var url = $"{module.Api.Trim('/')}?lang={Uri.EscapeDataString(language)}&base={Uri.EscapeDataString(folder)}&path={Uri.EscapeDataString(path)}&page={page}&query={Uri.EscapeDataString(query)}";
        var name = $"The module at {module.Api}";
        using var response = await http.SendAsync(options.CurrentValue, tenant.Required.Id, name, url, ct);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.NotFound) return null;
        if (response.StatusCode != HttpStatusCode.OK)
            throw new SiteSourceException($"{name} answered {(int)response.StatusCode}.");
        try { return ModulePage.Parse(await response.Content.ReadAsStringAsync(ct), module.AcceptForms ? folder : null); }
        catch (JsonException e) { throw new SiteSourceException($"{name} answered a page Site cannot use: {e.Message}", e); }
    }

    public async Task<ModulePage?> PostAsync(ModulePagesOptions module, string language, string folder, string path, IReadOnlyDictionary<string, string> fields, CancellationToken ct)
    {
        var url = $"{module.Api.Trim('/')}?lang={Uri.EscapeDataString(language)}&base={Uri.EscapeDataString(folder)}&path={Uri.EscapeDataString(path)}";
        var name = $"The module at {module.Api}";
        var body = JsonSerializer.SerializeToUtf8Bytes(new { fields });
        using var response = await http.SendAsync(options.CurrentValue, tenant.Required.Id, name, HttpMethod.Post, url, null, body, ct);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.NotFound) return null;
        // 200 is a page; a module may also answer a page with 400/429/503 for a refused post (its own "status" says which).
        if (response.StatusCode != HttpStatusCode.OK)
            throw new SiteSourceException($"{name} answered {(int)response.StatusCode}.");
        try { return ModulePage.Parse(await response.Content.ReadAsStringAsync(ct), folder); }
        catch (JsonException e) { throw new SiteSourceException($"{name} answered a page Site cannot use: {e.Message}", e); }
    }
}
