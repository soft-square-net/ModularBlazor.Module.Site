using System.Xml.Linq;
using soft.square.net.WebApi.Modules.Site.UseCases.Pages;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;

namespace soft.square.net.WebApi.Modules.Site.UnitTests.Pages;

public sealed class AmpAndSitemapTests
{
    private static readonly XNamespace Map = "http://www.sitemaps.org/schemas/sitemap/0.9";
    private static readonly XNamespace Xhtml = "http://www.w3.org/1999/xhtml";
    private readonly FakeSource _source = new();
    private readonly FakeState _state = new();

    private Task<SiteResponse> Get(string path, string? lang = null, string? baseUrl = "https://news.example") =>
        Samples.Pages(_source, _state).GetAsync(new SiteRequest(path, lang, null, baseUrl), TestContext.Current.CancellationToken);

    /// <summary>English at /news/hello, Arabic at /news/مرحبا.</summary>
    private void Bilingual()
    {
        var english = Samples.Post(title: "Hello", path: "/news/hello");
        _source.Publish(english);
        var arabic = Samples.Post(title: "مرحبا", path: "/news/مرحبا", language: "ar");
        _source.Addresses[("/news/مرحبا", null)] = new SiteResolution(SiteAddressStatus.Found, "p1", Post: arabic);
    }

    [Fact]
    public async Task TheRightSlugServesTheAmpDesign()
    {
        Bilingual();
        _source.Views[("p1", SiteView.Amp)] = "<html amp></html>";

        var page = await Get("amp/p1/hello");

        page.Status.ShouldBe(200);
        page.Body.ShouldBe("<html amp></html>");
        _source.Calls.ShouldContain("resolve /news/hello");
    }

    [Fact]
    public async Task AnotherLanguagesSlugServesThatLanguage()
    {
        Bilingual();

        var page = await Get("amp/p1/مرحبا");

        page.Status.ShouldBe(200);
        page.Body.ShouldContain("<html amp lang=\"ar\" dir=\"rtl\">");
        page.Body.ShouldContain($"<link rel=\"canonical\" href=\"{SiteAddress.Encode("/news/مرحبا")}\">");
        page.Body.ShouldContain("<script async src=\"https://cdn.ampproject.org/v0.js\"></script>");
        page.Body.ShouldContain("<style amp-boilerplate>");
        page.Body.ShouldNotContain("rel=\"amphtml\"");
        page.ContentSecurityPolicy.ShouldBe(DefaultTemplate.AmpCsp);
        _source.Calls.ShouldContain("Amp p1 ar");
    }

    [Fact]
    public async Task TheAddressDecidesTheLanguageEvenWhenTheCanonicalWithoutOneNamesIt()
    {
        Bilingual();
        // As Content does: asked without a language, the post's own text beside another language's canonical address.
        _source.Posts[("p1", null)] = Samples.Post(title: "Hello", path: "/news/مرحبا");

        var page = await Get("amp/p1/مرحبا");

        page.Body.ShouldContain("<h1>مرحبا</h1>");
        page.Body.ShouldContain("lang=\"ar\" dir=\"rtl\"");
    }

    [Fact]
    public async Task ThePostsOwnSlugIsServedThoughNothingResolvesAtIt()
    {
        _source.Posts[("p1", null)] = Samples.Post(path: "/news/hello");

        (await Get("amp/p1/hello")).Status.ShouldBe(200);
    }

    [Fact]
    public async Task AWrongSlugRedirectsToTheRightOne()
    {
        Bilingual();

        var page = await Get("amp/p1/anything-else");

        page.Status.ShouldBe(301);
        page.Location.ShouldBe("/amp/p1/hello");
    }

    [Fact]
    public async Task AnEarlierSlugRedirectsToTheOneThatReplacedIt()
    {
        Bilingual();
        _source.Addresses[("/news/salam", null)] = new SiteResolution(SiteAddressStatus.Moved, "p1", "/news/مرحبا");

        var page = await Get("amp/p1/salam");

        page.Location.ShouldBe($"/amp/p1/{Uri.EscapeDataString("مرحبا")}");
    }

    [Fact]
    public async Task AnotherPostsSlugRedirectsToThisPosts()
    {
        Bilingual();
        _source.Publish(Samples.Post("p2", path: "/news/other"));

        (await Get("amp/p1/other")).Location.ShouldBe("/amp/p1/hello");
    }

    [Fact]
    public async Task ATakenDownPostsAmpPageIsGoneAndAnUnknownOnesNotFound()
    {
        _state.Gone.Add("p9");

        (await Get("amp/p9/hello")).Status.ShouldBe(410);
        (await Get("amp/p8/hello")).Status.ShouldBe(404);
    }

    [Fact]
    public async Task AStaleTakedownRecordDoesNotHideAPublishedPost()
    {
        Bilingual();
        _state.Gone.Add("p1");

        (await Get("amp/p1/hello")).Status.ShouldBe(200);
    }

    [Fact]
    public async Task ARecordThatCannotBeReadIsA503()
    {
        _state.Failure = new InvalidOperationException("the database is down");

        (await Get("amp/p9/hello")).Status.ShouldBe(503);
    }

    [Fact]
    public async Task APostWithoutAnAddressHasNoAmpPage()
    {
        _source.Posts[("p1", null)] = Samples.Post(path: null);

        (await Get("amp/p1/hello")).Status.ShouldBe(404);
    }

    [Fact]
    public async Task AnAmpRendererErrorIsA503()
    {
        Bilingual();
        _source.ViewFailure = new SiteSourceException("ContentDesigner answered 502.");

        (await Get("amp/p1/hello")).Status.ShouldBe(503);
    }

    [Fact]
    public async Task RobotsNamesTheSitemap()
    {
        var robots = await Get("robots.txt");

        robots.Body.ShouldBe("User-agent: *\nAllow: /\n\nSitemap: https://news.example/sitemap.xml\n");
        robots.ContentType.ShouldBe("text/plain; charset=utf-8");
        (await Get("robots.txt", baseUrl: null)).Body.ShouldBe("User-agent: *\nAllow: /\n");
    }

    [Fact]
    public async Task ASmallSiteHasOneSitemapWithEachAddressAndItsAlternates()
    {
        _source.Items.Add(new SiteListItem("p1", [new("en", "/news/hello"), new("ar", "/news/مرحبا")], TestClock.Start));
        _source.Items.Add(new SiteListItem("p2", [new(null, "/news/p2"), new("en", "//evil.example")], TestClock.Start));

        var response = await Get("sitemap.xml");

        response.ContentType.ShouldBe("application/xml; charset=utf-8");
        var urls = XDocument.Parse(response.Body).Root!.Elements(Map + "url").ToList();
        urls.Select(u => u.Element(Map + "loc")!.Value).ShouldBe(
            ["https://news.example/news/hello", "https://news.example" + SiteAddress.Encode("/news/مرحبا"), "https://news.example/news/p2"]);
        urls[0].Elements(Xhtml + "link").Select(l => l.Attribute("hreflang")!.Value).ShouldBe(["en", "ar"]);
        urls[2].Elements(Xhtml + "link").ShouldBeEmpty();
        urls[0].Element(Map + "lastmod")!.Value.ShouldBe("2026-11-28T09:00:00Z");
    }

    [Fact]
    public async Task ALargeSiteHasAnIndexOfSitemaps()
    {
        for (var i = 0; i < Sitemaps.PostsPerFile * 2 + 1; i++)
            _source.Items.Add(new SiteListItem($"p{i}", [new(null, $"/news/p{i}")], TestClock.Start));

        var index = XDocument.Parse((await Get("sitemap.xml")).Body).Root!;
        index.Name.ShouldBe(Map + "sitemapindex");
        index.Elements(Map + "sitemap").Select(s => s.Value).ShouldBe(
            ["https://news.example/sitemap-1.xml", "https://news.example/sitemap-2.xml", "https://news.example/sitemap-3.xml"]);

        XDocument.Parse((await Get("sitemap-1.xml")).Body).Root!.Elements().Count().ShouldBe(500);
        XDocument.Parse((await Get("sitemap-3.xml")).Body).Root!.Elements().Count().ShouldBe(1);
        (await Get("sitemap-4.xml")).Status.ShouldBe(404);
    }

    [Theory]
    [InlineData("sitemap-0.xml")]
    [InlineData("sitemap-01.xml")]
    [InlineData("sitemap--1.xml")]
    [InlineData("sitemap-99999999999.xml")]
    [InlineData("sitemap-.xml")]
    public async Task OnlyWholeFileNumbersAreSitemaps(string path) => (await Get(path)).Status.ShouldBe(404);

    [Fact]
    public async Task AnEmptySiteHasAnEmptySitemap() =>
        XDocument.Parse((await Get("sitemap.xml")).Body).Root!.Elements().ShouldBeEmpty();
}
