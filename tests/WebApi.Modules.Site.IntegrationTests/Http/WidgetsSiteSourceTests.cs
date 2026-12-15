using System.Net;
using soft.square.net.WebApi.Modules.Site.Infrastructure.Http;
using soft.square.net.WebApi.Modules.Site.UseCases;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;
using soft.square.net.WebApi.Modules.Site.UseCases.Widgets;
using static soft.square.net.WebApi.Modules.Site.IntegrationTests.Http.ContentSiteSourceTests;

namespace soft.square.net.WebApi.Modules.Site.IntegrationTests.Http;

/// <summary>The Widgets module's answer over HTTP: the widgets of a page.</summary>
public sealed class WidgetsSiteSourceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly FakeGateway _gateway = new();

    [Fact]
    public async Task APageIsAskedByKindLanguagePostAndSectionWithTheTenant()
    {
        _gateway.Answer(HttpStatusCode.OK, """{"version":2,"areas":{"post.after-body":[{"id":"w1","type":"related","html":"<p>x</p>"}]}}""");

        var page = (await Source().GetPageAsync(new WidgetsQuery(WidgetsQuery.Post, "ar", "abc 1", "12"), Ct))!;

        var request = _gateway.Requests.ShouldHaveSingleItem();
        request.RequestUri!.AbsoluteUri.ShouldBe("http://gateway.test/api/widgets/public/page?kind=post&lang=ar&post=abc%201&section=12");
        request.Headers.GetValues("X-Tenant").ShouldBe(["acme"]);
        page.Version.ShouldBe(2);
        page.Html(WidgetAreas.PostAfterBody).ShouldBe("<p>x</p>");
    }

    [Fact]
    public async Task NoWidgetsIsNoneAnAbsentModuleIsNullAndAFailureOrBadJsonThrows()
    {
        _gateway.Answer(HttpStatusCode.NotFound, """{"detail":"No widgets: nothing configured."}""", "application/problem+json");
        (await Source().GetPageAsync(new WidgetsQuery(WidgetsQuery.Home, "ar"), Ct)).ShouldBe(WidgetsPage.None);
        _gateway.Answer(HttpStatusCode.NotFound, "", "text/plain");
        (await Source().GetPageAsync(new WidgetsQuery(WidgetsQuery.Home, "ar"), Ct)).ShouldBeNull();
        _gateway.Answer(HttpStatusCode.Unauthorized, "");
        (await Source().GetPageAsync(new WidgetsQuery(WidgetsQuery.Home, "ar"), Ct)).ShouldBeNull();
        _gateway.Answer(HttpStatusCode.InternalServerError, "");
        await Should.ThrowAsync<SiteSourceException>(() => Source().GetPageAsync(new WidgetsQuery(WidgetsQuery.Home, "ar"), Ct));
        _gateway.Answer(HttpStatusCode.OK, "[]");
        await Should.ThrowAsync<SiteSourceException>(() => Source().GetPageAsync(new WidgetsQuery(WidgetsQuery.Home, "ar"), Ct));
    }

    private WidgetsSiteSource Source() =>
        new(new SiteHttpClient(_gateway, TimeSpan.FromSeconds(5)), new TestTenant("acme"),
            new ContentSiteSourceTests.Monitor(new SiteOptions { ApiBaseUrl = "http://gateway.test" }));
}
