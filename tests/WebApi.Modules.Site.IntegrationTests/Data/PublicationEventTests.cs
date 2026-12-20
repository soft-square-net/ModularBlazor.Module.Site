using System.Text.Json;
using soft.square.net.Content.Contracts;
using soft.square.net.WebApi.Contracts.Messaging;
using soft.square.net.WebApi.Modules.Site.Infrastructure.Data;
using soft.square.net.WebApi.Modules.Site.UseCases.Events;
using soft.square.net.WebApi.Modules.Site.UseCases.Formats;
using soft.square.net.WebApi.Modules.Site.Web;

namespace soft.square.net.WebApi.Modules.Site.IntegrationTests.Data;

public sealed class PublicationEventTests : IDisposable
{
    private readonly SiteDatabase _database = new();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _database.Dispose();

    /// <summary>As the platform's inbox does: a new scope, the handler, one save.</summary>
    private async Task Deliver(string type, object data, string tenant = "acme")
    {
        await using var db = _database.For(tenant);
        var envelope = new IntegrationEnvelope(Guid.NewGuid(), type, tenant, "post:1", DateTimeOffset.UtcNow, "c", "content",
            JsonSerializer.SerializeToElement(data, data.GetType(), IntegrationEnvelope.JsonOptions));
        await new PublicationChangedHandler(new SiteState(db, TimeProvider.System)).HandleAsync(envelope, Ct);
        await db.SaveChangesAsync(Ct);
    }

    private async Task<(Guid Stamp, bool Gone)> Read(string publicId, string tenant = "acme")
    {
        await using var db = _database.For(tenant);
        var state = new SiteState(db, TimeProvider.System);
        return (await state.ReadAsync(Ct), await state.IsGoneAsync(publicId, Ct));
    }

    private static PostPublication Publication(int version) => new(1, "p1", version, PostPublicationChanges.Published,
        "post.news", "T", "press", "cat", ["cat"], null, null, "/api/content/public/p1", "/news/t", "news",
        [new PostAddressRef("en", "/news/t")], [], [], "owner", [], DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, "owner");

    private static PostUnpublished Removal(int version) => new(1, "p1", version, PostRemovalReason.Takedown, "post.news",
        "press", "cat", ["cat"], null, null, "/api/content/public/p1", "/news/t", [], [], "owner", [], DateTimeOffset.UtcNow, "desk");

    [Fact]
    public async Task EveryEventGivesTheTenantANewStamp()
    {
        (await Read("p1")).Stamp.ShouldBe(Guid.Empty);
        var seen = new HashSet<Guid> { Guid.Empty };

        await Deliver(ContentEventTypes.PostPublished, Publication(2));
        seen.Add((await Read("p1")).Stamp).ShouldBeTrue();
        await Deliver(ContentEventTypes.PostUpdated, Publication(3));
        seen.Add((await Read("p1")).Stamp).ShouldBeTrue();
        await Deliver(ContentEventTypes.PostUnpublished, Removal(4));
        seen.Add((await Read("p1")).Stamp).ShouldBeTrue();
        await Deliver("contentdesigner.design-published.v1", new { publicId = "p1", version = 1 });
        seen.Add((await Read("p1")).Stamp).ShouldBeTrue();
        // The additive `outputs` of a design with a page for each view changes nothing about the eviction: one stamp retires every view.
        await Deliver("contentdesigner.design-published.v1", new { publicId = "p1", version = 2, outputs = new[] { "mobile", "desktop" } });
        seen.Add((await Read("p1")).Stamp).ShouldBeTrue();
        // A display of DynamicFields: Content draws the lists and formats with it.
        await Deliver("dynamicfields.display-published.v1", new { field = "post.news", display = "card", revision = 2 });
        seen.Add((await Read("p1")).Stamp).ShouldBeTrue();

        // Another tenant's stamp is its own.
        (await Read("p1", "globex")).Stamp.ShouldBe(Guid.Empty);
        await using var db = _database.For("acme");
        db.CacheStamps.Count().ShouldBe(1);
    }

    [Fact]
    public async Task ATakedownIsRecordedAndARepublicationEndsIt()
    {
        await Deliver(ContentEventTypes.PostUnpublished, Removal(4));
        (await Read("p1")).Gone.ShouldBeTrue();
        (await Read("P1")).Gone.ShouldBeFalse();
        (await Read("p1", "globex")).Gone.ShouldBeFalse();

        await Deliver(ContentEventTypes.PostPublished, Publication(6));
        (await Read("p1")).Gone.ShouldBeFalse();
    }

    [Fact]
    public async Task AnOlderEventThatArrivesLateChangesNothingButTheStamp()
    {
        await Deliver(ContentEventTypes.PostUnpublished, Removal(5));
        var before = await Read("p1");

        await Deliver(ContentEventTypes.PostUpdated, Publication(4));

        var after = await Read("p1");
        after.Gone.ShouldBeTrue();
        after.Stamp.ShouldNotBe(before.Stamp);
    }

    [Fact]
    public async Task AnEventWithUnexpectedDataStillRetiresTheCache()
    {
        await Deliver(ContentEventTypes.PostUpdated, new { somethingElse = true });

        (await Read("p1")).Stamp.ShouldNotBe(Guid.Empty);
    }

    [Theory]
    [InlineData("content.post-published.v1")]
    [InlineData("content.post-updated.v1")]
    [InlineData("content.post-unpublished.v1")]
    [InlineData("contentdesigner.design-published.v1")]
    [InlineData("contentdesigner.design-withdrawn.v1")]
    [InlineData("dynamicfields.display-published.v1")]
    public void TheManifestSubscribesToWhatChangesTheSite(string type) =>
        new SiteModule().Manifest.Subscriptions.ShouldContain(pattern => IntegrationTypes.Matches(pattern, type));

    [Theory]
    [InlineData("content.post-changed.v1")]
    [InlineData("content.content-changed.v1")]
    public void DraftWorkDoesNotTouchTheCache(string type) =>
        new SiteModule().Manifest.Subscriptions.ShouldNotContain(pattern => IntegrationTypes.Matches(pattern, type));

    [Fact]
    public void TheDefaultSettingsPointAtNoStack()
    {
        var settings = new SiteModule().Manifest.DefaultSettings;
        settings["Site:ApiBaseUrl"].ShouldBe("");
        settings.Values.ShouldNotContain(v => v != null && v.Contains("localhost"));
    }

    // ---- reader formats (Module.Readers' site settings) ----

    private async Task DeliverSettings(object data, DateTimeOffset at, string tenant = "acme")
    {
        await using var db = _database.For(tenant);
        var envelope = new IntegrationEnvelope(Guid.NewGuid(), FormatSettingsHandler.EventType, tenant, "site", at, "c", "readers",
            JsonSerializer.SerializeToElement(data, data.GetType(), IntegrationEnvelope.JsonOptions));
        await new FormatSettingsHandler(new SiteState(db, TimeProvider.System)).HandleAsync(envelope, Ct);
        await db.SaveChangesAsync(Ct);
    }

    private async Task<SiteFormats?> Formats(string tenant = "acme")
    {
        await using var db = _database.For(tenant);
        return await new SiteState(db, TimeProvider.System).FormatsAsync(Ct);
    }

    [Fact]
    public async Task The_newest_reader_formats_of_Module_Readers_are_kept_per_tenant()
    {
        var now = DateTimeOffset.UtcNow;
        await DeliverSettings(new { hosts = new[] { "a.example" } }, now); // an older Module.Readers: no formats
        (await Formats()).ShouldBeNull();
        (await Read("p1")).Stamp.ShouldBe(Guid.Empty);

        await DeliverSettings(new { formats = new { consent = "Measure", exploration = 80, allowed = new[] { "full", "full-skim", "card" } } }, now);
        var kept = (await Formats())!;
        (kept.Consent, kept.Exploration).ShouldBe(("measure", 50));
        kept.Allowed.ShouldBe(["full", "full-skim"]);
        var stamp = (await Read("p1")).Stamp;
        stamp.ShouldNotBe(Guid.Empty);

        // An older event changes nothing, not even the stamp; a newer one wins.
        await DeliverSettings(new { formats = new { consent = "off", exploration = 0, allowed = new[] { "full" } } }, now.AddMinutes(-1));
        (await Formats())!.Consent.ShouldBe("measure");
        (await Read("p1")).Stamp.ShouldBe(stamp);
        await DeliverSettings(new { formats = new { consent = "off", exploration = 0, allowed = new[] { "full" } } }, now.AddMinutes(1));
        (await Formats())!.Consent.ShouldBe("off");

        (await Formats("globex")).ShouldBeNull();
    }
}
