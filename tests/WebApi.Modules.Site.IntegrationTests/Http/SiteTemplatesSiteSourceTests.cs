using System.Net;
using soft.square.net.WebApi.Modules.Site.Infrastructure.Http;
using soft.square.net.WebApi.Modules.Site.UseCases;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;
using soft.square.net.WebApi.Modules.Site.UseCases.Templates;
using static soft.square.net.WebApi.Modules.Site.IntegrationTests.Http.ContentSiteSourceTests;

namespace soft.square.net.WebApi.Modules.Site.IntegrationTests.Http;

/// <summary>The SiteTemplates module's answers over HTTP: the main menu.</summary>
public sealed class SiteTemplatesSiteSourceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly FakeGateway _gateway = new();

    [Fact]
    public async Task TheMenuIsAskedInALanguageWithTheTenant()
    {
        _gateway.Answer(HttpStatusCode.OK, """{"version":2,"entries":[{"term":"sport","title":"رياضة","entries":[{"term":"football","title":"كرة القدم"}]}]}""");

        var menu = (await Source().GetMenuAsync("ar", Ct))!;

        var request = _gateway.Requests.ShouldHaveSingleItem();
        request.RequestUri!.AbsoluteUri.ShouldBe("http://gateway.test/api/sitetemplates/public/menu?lang=ar");
        request.Headers.GetValues("X-Tenant").ShouldBe(["acme"]);
        menu.Entries.Single().Entries.Single().Title.ShouldBe("كرة القدم");
    }

    [Fact]
    public async Task NoMenuIsNoneAnAbsentModuleIsNullAndAFailureOrBadJsonThrows()
    {
        _gateway.Answer(HttpStatusCode.NotFound, """{"detail":"No menu: the site shows its home page's sections."}""", "application/problem+json");
        (await Source().GetMenuAsync("ar", Ct)).ShouldBeSameAs(SiteMenu.None);
        _gateway.Answer(HttpStatusCode.NotFound, "", "text/plain");
        (await Source().GetMenuAsync("ar", Ct)).ShouldBeNull();
        _gateway.Answer(HttpStatusCode.Unauthorized, "");
        (await Source().GetMenuAsync("ar", Ct)).ShouldBeNull();
        _gateway.Answer(HttpStatusCode.InternalServerError, "");
        await Should.ThrowAsync<SiteSourceException>(() => Source().GetMenuAsync("ar", Ct));
        _gateway.Answer(HttpStatusCode.OK, "[]");
        await Should.ThrowAsync<SiteSourceException>(() => Source().GetMenuAsync("ar", Ct));
    }

    private SiteTemplatesSiteSource Source() =>
        new(new SiteHttpClient(_gateway, TimeSpan.FromSeconds(5)), new TestTenant("acme"),
            new ContentSiteSourceTests.Monitor(new SiteOptions { ApiBaseUrl = "http://gateway.test" }));
}
