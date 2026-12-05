using System.Net;
using soft.square.net.WebApi.Modules.Site.Infrastructure.Http;
using soft.square.net.WebApi.Modules.Site.UseCases;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;
using static soft.square.net.WebApi.Modules.Site.IntegrationTests.Http.ContentSiteSourceTests;

namespace soft.square.net.WebApi.Modules.Site.IntegrationTests.Http;

/// <summary>The app-link files over HTTP from the Readers service.</summary>
public sealed class ReadersAppLinkFilesTests
{
    private readonly FakeGateway _readers = new();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ReadersAppLinkFiles Files(string url = "https://api.readers.test/") =>
        new(new SiteHttpClient(_readers, TimeSpan.FromSeconds(5)), new ContentSiteSourceTests.Monitor(new SiteOptions { ReadersApiUrl = url }));

    [Fact]
    public async Task TheFileIsAskedAnonymouslyForTheSiteHost()
    {
        _readers.Answer(HttpStatusCode.OK, """{"applinks":{}}""", cacheControl: "public, max-age=60");

        var file = (await Files().GetAsync("acme.localhost", "apple-app-site-association", Ct))!;

        var request = _readers.Requests.ShouldHaveSingleItem();
        request.RequestUri!.AbsoluteUri.ShouldBe("https://api.readers.test/.well-known/apple-app-site-association");
        request.Headers.GetValues("X-Readers-Site").ShouldBe(["acme.localhost"]);
        request.Headers.Contains("X-Tenant").ShouldBeFalse();
        request.Headers.Authorization.ShouldBeNull();
        file.Status.ShouldBe(200);
        file.Body.ShouldBe("""{"applinks":{}}""");
        file.ContentType.ShouldBe("application/json; charset=utf-8");
        file.CacheControl.ShouldBe("public, max-age=60");
    }

    [Fact]
    public async Task NotConfiguredNotFoundAndDownAreToldApart()
    {
        (await Files("").GetAsync("acme.localhost", "assetlinks.json", Ct)).ShouldBeNull();
        _readers.Requests.ShouldBeEmpty();

        _readers.Answer(HttpStatusCode.NotFound, "{}");
        (await Files().GetAsync("acme.localhost", "assetlinks.json", Ct))!.Status.ShouldBe(404);

        _readers.Failure = new HttpRequestException("refused");
        await Should.ThrowAsync<SiteSourceException>(() => Files().GetAsync("acme.localhost", "assetlinks.json", Ct));
        await Should.ThrowAsync<SiteSourceException>(() => Files("ftp://x").GetAsync("acme.localhost", "assetlinks.json", Ct));
    }
}
