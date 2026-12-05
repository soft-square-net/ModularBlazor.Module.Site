using soft.square.net.WebApi.Modules.Site.UseCases.Pages;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;

namespace soft.square.net.WebApi.Modules.Site.UnitTests.Pages;

/// <summary>The app-link files: answered by the Readers service for the exact host, never redirected.</summary>
public sealed class AppLinkTests
{
    private sealed class FakeAppLinks : IAppLinkFiles
    {
        public List<(string Host, string File)> Calls { get; } = [];
        public AppLinkFile? Answer { get; set; } = new(200, "application/json", """[{"relation":[]}]""", "public, max-age=60");
        public bool Configured { get; set; } = true;
        public bool Down { get; set; }

        public Task<AppLinkFile?> GetAsync(string host, string file, CancellationToken ct)
        {
            Calls.Add((host, file));
            if (Down) throw new SiteSourceException("down");
            return Task.FromResult(Configured ? Answer : null);
        }
    }

    private readonly FakeSource _source = new();
    private readonly FakeAppLinks _links = new();

    private Task<SiteResponse> Get(string path, string host = "news.example:5080", IAppLinkFiles? links = null) =>
        Samples.Pages(_source, appLinks: links ?? _links)
            .GetAsync(new SiteRequest(path) { Host = host }, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(".well-known/assetlinks.json", "assetlinks.json")]
    [InlineData(".well-known/apple-app-site-association", "apple-app-site-association")]
    public async Task TheFileComesFromReadersForTheHostWithoutItsPort(string path, string file)
    {
        var answer = await Get(path);

        answer.Status.ShouldBe(200);
        answer.ContentType.ShouldBe("application/json");
        answer.Body.ShouldBe("""[{"relation":[]}]""");
        answer.CacheControl.ShouldBe("public, max-age=60");
        answer.Location.ShouldBeNull();
        _links.Calls.ShouldBe([("news.example", file)]);
        _source.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task AHostThatWouldBeRedirectedStillGetsItsOwnFile()
    {
        // Module.Seo's primary host is news.example: pages on other hosts move there, the app-link file does not.
        var answer = await Get(".well-known/assetlinks.json", host: "ar.news.example");

        answer.Status.ShouldBe(200);
        _links.Calls.ShouldBe([("ar.news.example", "assetlinks.json")]);
    }

    [Fact]
    public async Task WithoutReadersOrAnAppTheFileIsNotFound()
    {
        _links.Configured = false;
        (await Get(".well-known/assetlinks.json")).Status.ShouldBe(404);

        _links.Configured = true;
        _links.Answer = new AppLinkFile(404, null, "", null);
        (await Get(".well-known/apple-app-site-association")).Status.ShouldBe(404);

        var noService = await Samples.Pages(_source).GetAsync(new SiteRequest(".well-known/assetlinks.json") { Host = "news.example" },
            TestContext.Current.CancellationToken);
        noService.Status.ShouldBe(404);
    }

    [Fact]
    public async Task ReadersBeingDownIsAFailureNotAMissingFile()
    {
        _links.Down = true;

        var answer = await Get(".well-known/assetlinks.json");

        answer.Status.ShouldBe(503);
        answer.Caching.ShouldBe(SiteCaching.Never);
    }
}
