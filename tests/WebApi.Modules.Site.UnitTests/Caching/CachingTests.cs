using Microsoft.Extensions.Logging.Abstractions;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Site.UseCases;
using soft.square.net.WebApi.Modules.Site.UseCases.Caching;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;

namespace soft.square.net.WebApi.Modules.Site.UnitTests.Caching;

public sealed class CachingTests : IDisposable
{
    private readonly TestClock _clock = new();
    private readonly SiteOptions _options = new() { CacheSeconds = 60, StampCheckSeconds = 2 };
    private readonly FakeSource _source = new();
    private readonly FakeState _state = new();
    private readonly SiteCache _cache;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public CachingTests() => _cache = new SiteCache(new Monitor<SiteOptions>(_options), _clock, NullLogger<SiteCache>.Instance);

    public void Dispose() => _cache.Dispose();

    private sealed class Tenant(string id) : ITenantContext
    {
        TenantInfo? ITenantContext.Tenant { get; } = new(id, id, TenantStatus.Active, [], "", "");
        public string? ResolvedBy => "test";
    }

    /// <summary>One request's source, over the replica's one cache.</summary>
    private CachingSiteSource Request(string tenant = "acme", FakeSource? source = null) =>
        new(source ?? _source, _cache, _state, new Tenant(tenant));

    private int Asked(string call) => _source.Calls.Count(c => c == call);

    [Fact]
    public async Task AnAnswerIsReusedUntilItsLifetimeEnds()
    {
        _source.Publish(Samples.Post());

        await Request().ResolveAsync("/news/a-headline", null, Ct);
        _clock.Advance(TimeSpan.FromSeconds(59));
        await Request().ResolveAsync("/news/a-headline", null, Ct);
        Asked("resolve /news/a-headline").ShouldBe(1);

        _clock.Advance(TimeSpan.FromSeconds(1));
        await Request().ResolveAsync("/news/a-headline", null, Ct);
        Asked("resolve /news/a-headline").ShouldBe(2);
    }

    [Fact]
    public async Task ANewStampRetiresEverythingOnceItIsSeen()
    {
        _source.Publish(Samples.Post());
        var source = Request();
        (await source.ResolveAsync("/news/a-headline", null, Ct)).Status.ShouldBe(SiteAddressStatus.Found);
        (await source.ResolveAsync("/news/later", null, Ct)).Status.ShouldBe(SiteAddressStatus.NotFound);
        await source.ListPublishedAsync(1, 500, Ct);
        await source.GetViewAsync("p1", "en", SiteView.Page, Ct);

        // Taken down and replaced, and the event arrived (perhaps on another replica).
        _source.Addresses[("/news/a-headline", null)] = new SiteResolution(SiteAddressStatus.Gone, "p1");
        await _state.RenewStampAsync(Ct);
        // The replica has not looked yet.
        (await Request().ResolveAsync("/news/a-headline", null, Ct)).Status.ShouldBe(SiteAddressStatus.Found);

        _clock.Advance(TimeSpan.FromSeconds(2));
        (await Request().ResolveAsync("/news/a-headline", null, Ct)).Status.ShouldBe(SiteAddressStatus.Gone);
        await Request().ResolveAsync("/news/later", null, Ct);
        await Request().ListPublishedAsync(1, 500, Ct);
        await Request().GetViewAsync("p1", "en", SiteView.Page, Ct);
        Asked("resolve /news/later").ShouldBe(2);
        Asked("list 1 500").ShouldBe(2);
        Asked("Page p1 en").ShouldBe(2);
    }

    [Fact]
    public async Task EachViewOfAPostIsItsOwnEntryAndANewStampRetiresThemAll()
    {
        _source.Views[("p1", SiteView.Page)] = "mobile";
        _source.Views[("p1", SiteView.Tablet)] = "tablet";
        _source.Views[("p1", SiteView.Desktop)] = "desktop";
        _source.PerView.Add("p1");

        foreach (var view in new[] { SiteView.Page, SiteView.Tablet, SiteView.Desktop })
            (await Request().GetViewAsync("p1", "en", view, Ct))!.Html.ShouldBe(view switch { SiteView.Page => "mobile", SiteView.Tablet => "tablet", _ => "desktop" });
        // Kept apart, and each kept: asking again reads nothing.
        (await Request().GetViewAsync("p1", "en", SiteView.Desktop, Ct))!.Html.ShouldBe("desktop");
        (await Request().GetViewAsync("p1", "en", SiteView.Tablet, Ct))!.Html.ShouldBe("tablet");
        Asked("Page p1 en").ShouldBe(1);
        Asked("Tablet p1 en").ShouldBe(1);
        Asked("Desktop p1 en").ShouldBe(1);

        // design-published: the stamp is renewed, and every view is read again once it is seen.
        await _state.RenewStampAsync(Ct);
        _clock.Advance(TimeSpan.FromSeconds(2));
        foreach (var view in new[] { SiteView.Page, SiteView.Tablet, SiteView.Desktop })
            await Request().GetViewAsync("p1", "en", view, Ct);
        Asked("Page p1 en").ShouldBe(2);
        Asked("Tablet p1 en").ShouldBe(2);
        Asked("Desktop p1 en").ShouldBe(2);
    }

    [Fact]
    public async Task TheStampIsReadOnceInItsInterval()
    {
        for (var i = 0; i < 5; i++) await Request().ResolveAsync("/news/x", null, Ct);
        _state.Reads.ShouldBe(1);
    }

    [Fact]
    public async Task NoDesignIsKeptButAFailureIsNot()
    {
        await Request().GetViewAsync("p1", "en", SiteView.Page, Ct);
        await Request().GetViewAsync("p1", "en", SiteView.Page, Ct);
        Asked("Page p1 en").ShouldBe(1);

        _source.ViewFailure = new SiteSourceException("down");
        await Should.ThrowAsync<SiteSourceException>(() => Request().GetViewAsync("p2", "en", SiteView.Page, Ct));
        _source.ViewFailure = null;
        await Request().GetViewAsync("p2", "en", SiteView.Page, Ct);
        Asked("Page p2 en").ShouldBe(2);
    }

    [Fact]
    public async Task NothingStaleIsServedWhenTheSourceFails()
    {
        _source.Publish(Samples.Post());
        await Request().ResolveAsync("/news/a-headline", null, Ct);
        _clock.Advance(TimeSpan.FromSeconds(61));
        _source.Failure = new SiteSourceException("down");

        await Should.ThrowAsync<SiteSourceException>(() => Request().ResolveAsync("/news/a-headline", null, Ct));
    }

    [Fact]
    public async Task TenantsLanguagesAndViewsAreKeptApart()
    {
        var other = new FakeSource();
        _source.Publish(Samples.Post());

        (await Request("acme").ResolveAsync("/news/a-headline", null, Ct)).Status.ShouldBe(SiteAddressStatus.Found);
        (await Request("globex", other).ResolveAsync("/news/a-headline", null, Ct)).Status.ShouldBe(SiteAddressStatus.NotFound);
        await Request().ResolveAsync("/news/a-headline", "ar", Ct);
        await Request().GetViewAsync("p1", "en", SiteView.Page, Ct);
        await Request().GetViewAsync("p1", "ar", SiteView.Page, Ct);
        await Request().GetViewAsync("p1", "en", SiteView.Amp, Ct);
        await Request().GetPostAsync("p1", null, Ct);

        _source.Calls.Count.ShouldBe(6);
        other.Calls.Count.ShouldBe(1);
    }

    [Fact]
    public async Task AStampThatCannotBeReadBypassesTheCache()
    {
        _state.Failure = new InvalidOperationException("the database is down");

        await Request().ResolveAsync("/news/x", null, Ct);
        await Request().ResolveAsync("/news/x", null, Ct);

        Asked("resolve /news/x").ShouldBe(2);
    }

    [Fact]
    public async Task ZeroSecondsKeepsNothing()
    {
        _options.CacheSeconds = 0;

        await Request().ResolveAsync("/news/x", null, Ct);
        await Request().ResolveAsync("/news/x", null, Ct);

        Asked("resolve /news/x").ShouldBe(2);
    }

    [Fact]
    public async Task RequestsForOneKeyShareOneCallThatOneOfThemCannotCancel()
    {
        var calls = 0;
        var answer = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<string> Read()
        {
            Interlocked.Increment(ref calls);
            return answer.Task;
        }
        using var first = new CancellationTokenSource();

        var one = _cache.GetAsync("k", s => s.Length, Read, first.Token);
        var two = _cache.GetAsync("k", s => s.Length, Read, Ct);
        await first.CancelAsync();
        await Should.ThrowAsync<OperationCanceledException>(() => one);
        answer.SetResult("v");

        (await two).ShouldBe("v");
        (await _cache.GetAsync("k", s => s.Length, Read, Ct)).ShouldBe("v");
        calls.ShouldBe(1);
    }
}
