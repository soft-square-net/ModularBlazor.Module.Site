using System.Text.Json;
using System.Text.RegularExpressions;
using soft.square.net.WebApi.Modules.Site.UseCases.Caching;
using soft.square.net.WebApi.Modules.Site.UseCases.Events;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;

namespace soft.square.net.WebApi.Modules.Site.UseCases.Formats;

/// <summary>
/// How the site chooses a post's format for a reader (Personalized Formatter F3). A format is a page display of the post's
/// kind in DynamicFields: <c>full</c> (Standard, the post's own page) or <c>full-{name}</c>.
/// <list type="bullet">
/// <item><see cref="Off"/>: no script; every reader gets the post's page;</item>
/// <item><see cref="Contextual"/>: the page's script chooses from the device, the language and the post; it stores and
/// sends nothing, so it asks nothing;</item>
/// <item><see cref="Personalized"/>: it asks first; with consent it also uses a profile kept in the browser;</item>
/// <item><see cref="Measure"/>: as personalized, and a consented browser sends one anonymous beacon a view to Readers.</item>
/// </list>
/// </summary>
public sealed partial record SiteFormats(string Consent, int Exploration, IReadOnlyList<string> Allowed)
{
    public const string Off = "off";
    public const string Contextual = "contextual";
    public const string Personalized = "personalized";
    public const string Measure = "measure";
    /// <summary>The Standard format: the post's own page.</summary>
    public const string Standard = "full";
    public const int MaxExploration = 50;
    public const int MaxAllowed = 20;
    public const int KeyMaxLength = 64;

    public static IReadOnlyList<string> Modes { get; } = [Off, Contextual, Personalized, Measure];

    public static bool IsKey(string? key) => key is { Length: <= KeyMaxLength } && Key().IsMatch(key);

    public bool IsOn => Consent != Off;

    public bool Allows(string key) => IsOn && Allowed.Contains(key, StringComparer.Ordinal);

    /// <summary>Known values only: an unknown mode is <see cref="Contextual"/>, the share is clamped, bad keys are dropped.</summary>
    public static SiteFormats Of(string? consent, int exploration, IEnumerable<string?>? allowed)
    {
        var mode = (consent ?? "").Trim().ToLowerInvariant();
        return new SiteFormats(Modes.Contains(mode) ? mode : Contextual, Math.Clamp(exploration, 0, MaxExploration),
            [.. (allowed ?? []).Select(k => (k ?? "").Trim().ToLowerInvariant()).Where(IsKey).Distinct(StringComparer.Ordinal).Take(MaxAllowed)]);
    }

    [GeneratedRegex(@"^full(-[a-z0-9]+)*\z")]
    private static partial Regex Key();
}

/// <summary>
/// Settings <c>Site:Formats:*</c>: the format settings of a tenant whose Module.Readers has sent none, and where a
/// consented browser sends its beacon.
/// </summary>
public sealed class FormatOptions
{
    public string Consent { get; set; } = SiteFormats.Contextual;
    public int Exploration { get; set; } = 10;
    /// <summary>Format keys, separated by commas.</summary>
    public string Allowed { get; set; } = "full,full-visual,full-skim,full-long-read,full-listen";
    /// <summary>
    /// Readers' beacon address, e.g. <c>https://readers.example.com/v1/formats/beacon</c>. Empty: nothing is ever sent,
    /// whatever the mode.
    /// </summary>
    public string BeaconUrl { get; set; } = "";

    public SiteFormats Defaults() => SiteFormats.Of(Consent, Exploration, Allowed.Split(','));

    /// <summary>The beacon's address when it is an absolute http(s) URL; null otherwise.</summary>
    public Uri? Beacon() =>
        Uri.TryCreate(BeaconUrl?.Trim(), UriKind.Absolute, out var url) && url.Scheme is "https" or "http" ? url : null;
}

/// <summary>The current tenant's format settings.</summary>
public interface ISiteFormats
{
    /// <summary>Never throws: settings that cannot be read are <see cref="SiteFormats.Off"/>.</summary>
    Task<SiteFormats> GetAsync(CancellationToken ct);
}

/// <summary>
/// The current tenant's format settings (scoped): what Module.Readers sent, else the module's settings. Read through the
/// site cache under the tenant's stamp, which the settings event renews.
/// </summary>
public sealed class SiteFormatsReader(ISiteState state, SiteCache cache, ITenantContext tenant, IOptionsMonitor<SiteOptions> options)
    : ISiteFormats
{
    public async Task<SiteFormats> GetAsync(CancellationToken ct)
    {
        var defaults = options.CurrentValue.Formats.Defaults();
        var tenantId = tenant.Required.Id;
        try
        {
            if (!cache.Enabled || await cache.StampAsync(tenantId, state, ct) is not { } stamp)
                return await state.FormatsAsync(ct) ?? defaults;
            var stored = await cache.GetAsync($"{tenantId}\n{stamp:n}\nformats", f => f is null ? 0 : 100 + f.Allowed.Sum(k => k.Length),
                () => state.FormatsAsync(CancellationToken.None), ct);
            return stored ?? defaults;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // The settings could not be read: the post's own page, never a guess at what the reader agreed to.
            return defaults with { Consent = SiteFormats.Off };
        }
    }
}

/// <summary>
/// <c>readers.site-settings-changed.v1</c> from Module.Readers on-prem: keeps its <c>formats</c> and retires the tenant's
/// cached pages (they carry the settings). An event without <c>formats</c> (an older Module.Readers) changes nothing.
/// </summary>
public sealed class FormatSettingsHandler(ISiteState state) : Contracts.Messaging.IIntegrationEventHandler
{
    public const string EventType = "readers.site-settings-changed.v1";

    private sealed record Settings(Formats? Formats);

    private sealed record Formats(string? Consent, int Exploration, List<string?>? Allowed);

    public async Task HandleAsync(Contracts.Messaging.IntegrationEnvelope envelope, CancellationToken ct)
    {
        if (envelope.Data.ValueKind != JsonValueKind.Object) return;
        if (envelope.DataAs<Settings>().Formats is not { } formats) return;
        if (await state.SetFormatsAsync(SiteFormats.Of(formats.Consent, formats.Exploration, formats.Allowed), envelope.OccurredAt, ct))
            await state.RenewStampAsync(ct);
    }
}
