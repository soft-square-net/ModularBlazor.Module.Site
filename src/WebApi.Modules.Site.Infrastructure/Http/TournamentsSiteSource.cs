using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Site.UseCases;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;
using soft.square.net.WebApi.Modules.Site.UseCases.Tournaments;

namespace soft.square.net.WebApi.Modules.Site.Infrastructure.Http;

/// <summary>
/// <see cref="ITournamentsSource"/> over the Tournament module's anonymous <c>/api/tournament/public</c>, through the gateway with
/// the tenant in <c>X-Tenant</c> (scoped). A 404 (a draft, an unknown id, or the module not mapped) and a 401 (the platform's
/// answer for an <c>/api</c> route nothing is mapped at) are "nothing here": null.
/// </summary>
public sealed class TournamentsSiteSource(SiteHttpClient http, ITenantContext tenant, IOptionsMonitor<SiteOptions> options) : ITournamentsSource
{
    private const string Module = "The Tournament module";

    public async Task<TournamentList?> ListAsync(string language, int page, CancellationToken ct) =>
        await GetAsync($"api/tournament/public/tournaments?lang={Uri.EscapeDataString(language)}&page={page}&pageSize=20", TournamentListJson.Parse, ct);

    public async Task<TournamentView?> GetAsync(int id, string language, bool arabicDigits, CancellationToken ct) =>
        await GetAsync($"api/tournament/public/tournaments/{id}?lang={Uri.EscapeDataString(language)}{Digits(arabicDigits)}", TournamentView.Parse, ct);

    public async Task<TournamentTeamView?> GetTeamAsync(int id, int teamId, string language, bool arabicDigits, CancellationToken ct) =>
        await GetAsync($"api/tournament/public/tournaments/{id}/teams/{teamId}?lang={Uri.EscapeDataString(language)}{Digits(arabicDigits)}", TournamentTeamView.Parse, ct);

    public async Task<TournamentMatchPage?> GetMatchAsync(int id, int number, string language, bool arabicDigits, CancellationToken ct) =>
        await GetAsync($"api/tournament/public/tournaments/{id}/matches/{number}?lang={Uri.EscapeDataString(language)}{Digits(arabicDigits)}", TournamentMatchPage.Parse, ct);

    public async Task<TournamentReportMatch?> GetReportMatchAsync(string reportPublicId, string language, CancellationToken ct) =>
        await GetAsync($"api/tournament/public/reports/{Uri.EscapeDataString(reportPublicId)}/match?lang={Uri.EscapeDataString(language)}", TournamentReportMatch.Parse, ct);

    private static string Digits(bool arabic) => arabic ? "&digits=arabic" : "";

    private async Task<T?> GetAsync<T>(string url, Func<string, T> parse, CancellationToken ct) where T : class
    {
        using var response = await http.SendAsync(options.CurrentValue, tenant.Required.Id, Module, url, ct);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.NotFound) return null;
        if (response.StatusCode != HttpStatusCode.OK)
            throw new SiteSourceException($"{Module} answered {(int)response.StatusCode} for {response.RequestMessage?.RequestUri?.AbsolutePath}.");
        try { return parse(await response.Content.ReadAsStringAsync(ct)); }
        catch (JsonException e) { throw new SiteSourceException($"{Module} answered something that is not the expected JSON.", e); }
    }
}
