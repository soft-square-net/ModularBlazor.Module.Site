using System.Text.Json;
using soft.square.net.Content.Contracts;
using soft.square.net.WebApi.Contracts.Messaging;
using soft.square.net.WebApi.Modules.Site.Core.PublicationAggregate;

namespace soft.square.net.WebApi.Modules.Site.UseCases.Events;

/// <summary>The integration events that change what the public site shows. The module publishes none.</summary>
public static class SiteSubscriptions
{
    /// <summary>
    /// ContentDesigner's word about published designs (<c>contentdesigner.design-published.v1</c>, and any other
    /// <c>design-*</c> event, such as a withdrawal). Without it, a new design shows after
    /// <see cref="SiteOptions.CacheSeconds"/> (and ContentDesigner's own render cache).
    /// </summary>
    public const string Designs = "contentdesigner.design-*.v1";

    /// <summary>Module.Readers' site settings, for the reader formats (<see cref="Formats.FormatSettingsHandler"/>).</summary>
    public const string ReadersSite = Formats.FormatSettingsHandler.EventType;

    /// <summary>The Widgets module's word that a tenant's widgets changed (<c>widgets.changed.v1</c>): the tenant's pages get a new stamp.</summary>
    public const string WidgetsChanged = "widgets.changed.v1";

    /// <summary>SiteTemplates' word that a tenant's templates changed (<c>sitetemplates.changed.v1</c>): a new stamp too.</summary>
    public const string TemplatesChanged = "sitetemplates.changed.v1";

    /// <summary>
    /// DynamicFields' word that a display of a field was published or removed (<c>dynamicfields.display-published.v1</c>):
    /// Content draws the list items and the reader formats with displays, so the tenant's pages get a new stamp.
    /// </summary>
    public const string Displays = "dynamicfields.display-published.v1";

    /// <summary>The patterns of the manifest's <c>Subscriptions</c>.</summary>
    public static IReadOnlyList<string> All { get; } =
        [ContentEventTypes.PostPublished, ContentEventTypes.PostUpdated, ContentEventTypes.PostUnpublished, Designs, Displays, ReadersSite, WidgetsChanged, TemplatesChanged];

    /// <summary>The patterns <see cref="PublicationChangedHandler"/> handles.</summary>
    public static IReadOnlyList<string> Publication { get; } =
        [ContentEventTypes.PostPublished, ContentEventTypes.PostUpdated, ContentEventTypes.PostUnpublished, Designs, Displays, WidgetsChanged, TemplatesChanged];
}

/// <summary>Where the publication events are recorded, in the module's tenant data.</summary>
public interface ISiteState : Caching.ICacheStamps
{
    /// <summary>Replaces the tenant's cache stamp. Staged: the caller's unit of work saves it.</summary>
    Task RenewStampAsync(CancellationToken ct);

    /// <summary>Records that a post is published or gone, unless a newer version is recorded. Staged, like the stamp.</summary>
    Task RecordAsync(string publicId, int version, bool gone, DateTimeOffset at, CancellationToken ct);

    /// <summary>True when the last the site heard of the post is that it was taken down.</summary>
    Task<bool> IsGoneAsync(string publicId, CancellationToken ct);

    /// <summary>The format settings Module.Readers sent; null when none arrived.</summary>
    Task<Formats.SiteFormats?> FormatsAsync(CancellationToken ct);

    /// <summary>Keeps format settings sent at <paramref name="at"/>, unless newer ones are kept. Staged, like the stamp.</summary>
    Task<bool> SetFormatsAsync(Formats.SiteFormats formats, DateTimeOffset at, CancellationToken ct);
}

/// <summary>
/// Retires the tenant's cached answers on every replica (a new cache stamp) and, for Content's events, records whether
/// the post is gone. The platform's inbox saves the changes with the event: no SaveChanges here.
/// </summary>
public sealed class PublicationChangedHandler(ISiteState state) : IIntegrationEventHandler
{
    /// <summary>The two fields both of Content's records (PostPublication, PostUnpublished) have; the rest is not needed.</summary>
    private sealed record PostRef(string? PublicId, int Version);

    public async Task HandleAsync(IntegrationEnvelope envelope, CancellationToken ct)
    {
        await state.RenewStampAsync(ct);

        bool? gone = envelope.Type switch
        {
            ContentEventTypes.PostPublished or ContentEventTypes.PostUpdated => false,
            ContentEventTypes.PostUnpublished => true,
            _ => null
        };
        if (gone is null || envelope.Data.ValueKind != JsonValueKind.Object) return;

        var post = envelope.DataAs<PostRef>();
        if (post.PublicId is { Length: > 0 and <= PublicationState.PublicIdMaxLength } publicId)
            await state.RecordAsync(publicId, post.Version, gone.Value, envelope.OccurredAt, ct);
    }
}
