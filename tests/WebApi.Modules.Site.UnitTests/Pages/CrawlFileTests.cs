using System.Xml.Linq;
using soft.square.net.WebApi.Modules.Site.UseCases.Ads;
using soft.square.net.WebApi.Modules.Site.UseCases.Pages;
using soft.square.net.WebApi.Modules.Site.UseCases.Seo;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;

namespace soft.square.net.WebApi.Modules.Site.UnitTests.Pages;

/// <summary>The crawl files: forwarded to Module.Seo, or Site's plain sitemap and robots.txt for a tenant without it.</summary>
public sealed class CrawlFileTests
{
    private static readonly XNamespace Map = "http://www.sitemaps.org/schemas/sitemap/0.9";
    private static readonly XNamespace Xhtml = "http://www.w3.org/1999/xhtml";
    private readonly FakeSource _source = new();
    private readonly FakeSeo _seo = new();
    private bool _indexable = true;

    private Task<SiteResponse> Get(string path, string? baseUrl = "https://news.example") =>
        Samples.Pages(_source, seo: _seo, indexable: _indexable)
            .GetAsync(new SiteRequest(path, BaseUrl: baseUrl) { Host = "news.example" }, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData("robots.txt")]
    [InlineData(".well-known/tdmrep.json")]
    [InlineData("sitemap.xml")]
    [InlineData("sitemap-pages.xml")]
    [InlineData("sitemap-posts-2026-12.xml")]
    [InlineData("sitemap-posts-2026-12-2.xml")]
    [InlineData("sitemap-news.xml")]
    [InlineData("en/feed.xml")]
    [InlineData("ar/atom.xml")]
    [InlineData("ar/politics/feed.xml")]
    [InlineData("en/tags/metro/atom.xml")]
    public async Task ModuleSeosFilesAreForwardedWithTheirTypeAndCaching(string path)
    {
        _seo.Files[path] = new SeoFile(200, "application/xml; charset=utf-8", "<x/>", "public, max-age=300");

        var file = await Get(path);

        file.Status.ShouldBe(200);
        file.Body.ShouldBe("<x/>");
        file.ContentType.ShouldBe("application/xml; charset=utf-8");
        file.CacheControl.ShouldBe("public, max-age=300");
        _seo.Calls.ShouldContain("file " + path);
        _source.Calls.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("de/feed.xml")] // not a site language
    [InlineData("en/a/b/feed.xml")] // no such page
    [InlineData("en/topics/metro/feed.xml")] // not the tag prefix
    public async Task WhatIsNotAFeedOfAPageIsNotForwarded(string path)
    {
        await Get(path);

        _seo.Calls.ShouldNotContain(c => c.StartsWith("file"));
    }

    [Fact]
    public async Task LlmsTxtIsForwardedOnlyWhenModuleSeoServesIt()
    {
        _seo.Files["llms.txt"] = new SeoFile(200, "text/plain; charset=utf-8", "# Daily", "public, max-age=3600");

        (await Get("llms.txt")).Status.ShouldBe(404);
        _seo.Calls.ShouldNotContain("file llms.txt");

        _seo.Settings = Samples.SeoSettings(llmsTxt: true);
        (await Get("llms.txt")).Body.ShouldBe("# Daily");
    }

    [Fact]
    public async Task ModuleSeosNotFoundIsTheSitesNotFoundPage()
    {
        var file = await Get("sitemap-posts-1999-01.xml");

        file.Status.ShouldBe(404);
        file.ContentType.ShouldBe(SiteResponse.Html);
    }

    [Fact]
    public async Task ModuleSeosUnavailableIsA503ThatNothingKeeps()
    {
        _seo.Files["sitemap.xml"] = new SeoFile(503, null, "", null);

        var file = await Get("sitemap.xml");

        file.Status.ShouldBe(503);
        file.Caching.ShouldBe(SiteCaching.Never);
    }

    [Fact]
    public async Task WithoutModuleSeoRobotsAllowsEverythingAndNamesThePlainSitemap()
    {
        _seo.Settings = null;

        var robots = await Get("robots.txt");

        robots.Body.ShouldBe("User-agent: *\nAllow: /\n\nSitemap: https://news.example/sitemap.xml\n");
        robots.ContentType.ShouldBe("text/plain; charset=utf-8");
        (await Get("robots.txt", baseUrl: null)).Body.ShouldBe("User-agent: *\nAllow: /\n");
        (await Get(".well-known/tdmrep.json")).Status.ShouldBe(404);
        (await Get("en/feed.xml")).Status.ShouldBe(404);
    }

    [Fact]
    public async Task WithoutModuleSeoAndNotIndexableRobotsDisallowsEverythingAndThereIsNoSitemap()
    {
        _seo.Settings = null;
        _indexable = false;

        var robots = await Get("robots.txt");

        robots.Body.ShouldBe("User-agent: *\nDisallow: /\n");
        robots.NoIndex.ShouldBeTrue();
        (await Get("sitemap.xml")).Status.ShouldBe(404);
    }

    [Fact]
    public async Task WhenModuleSeoFailsBeforeEverAnsweringTheFilesAre503()
    {
        _seo.Failure = new SiteSourceException("Module.Seo could not be reached.");

        (await Get("robots.txt")).Status.ShouldBe(503);
    }

    [Fact]
    public async Task ASmallSiteHasOneSitemapWithEachAddressAndItsAlternates()
    {
        _seo.Settings = null;
        _source.Items.Add(new SiteListItem("p1", [new("en", "/en/news/hello"), new("ar", "/ar/news/مرحبا")], TestClock.Start));
        _source.Items.Add(new SiteListItem("p2", [new(null, "/en/news/p2"), new("en", "//evil.example")], TestClock.Start));

        var response = await Get("sitemap.xml");

        response.ContentType.ShouldBe("application/xml; charset=utf-8");
        var urls = XDocument.Parse(response.Body).Root!.Elements(Map + "url").ToList();
        urls.Select(u => u.Element(Map + "loc")!.Value).ShouldBe(
            ["https://news.example/en/news/hello", "https://news.example" + SiteAddress.Encode("/ar/news/مرحبا"), "https://news.example/en/news/p2"]);
        urls[0].Elements(Xhtml + "link").Select(l => l.Attribute("hreflang")!.Value).ShouldBe(["en", "ar"]);
        urls[2].Elements(Xhtml + "link").ShouldBeEmpty();
        urls[0].Element(Map + "lastmod")!.Value.ShouldBe("2026-11-28T09:00:00Z");
    }

    [Fact]
    public async Task ALargeSiteHasAnIndexOfSitemaps()
    {
        _seo.Settings = null;
        for (var i = 0; i < Sitemaps.PostsPerFile * 2 + 1; i++)
            _source.Items.Add(new SiteListItem($"p{i}", [new(null, $"/en/news/p{i}")], TestClock.Start));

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
    public async Task OnlyWholeFileNumbersArePlainSitemaps(string path)
    {
        _seo.Settings = null;
        (await Get(path)).Status.ShouldBe(404);
    }

    [Fact]
    public async Task AnEmptySiteHasAnEmptyPlainSitemap()
    {
        _seo.Settings = null;
        XDocument.Parse((await Get("sitemap.xml")).Body).Root!.Elements().ShouldBeEmpty();
    }

    // ---- ads.txt ------------------------------------------------------------------------------------------------------

    private const string AdsTxt = "google.com, pub-1234567890123456, DIRECT, f08c47fec0942fa0\n";
    private readonly FakeAds _ads = new();
    private readonly AdsMemory _adsMemory = new();

    private Task<SiteResponse> GetAds(string path, string host = "news.example", bool withAds = true) =>
        Samples.Pages(_source, seo: _seo, ads: withAds ? _ads : null, adsMemory: _adsMemory)
            .GetAsync(new SiteRequest(path, BaseUrl: "https://news.example") { Host = host }, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData("ads.txt")]
    [InlineData("app-ads.txt")]
    public async Task AdsTxtIsTheAdsServersWithItsOwnCaching(string path)
    {
        _ads.AdsTxt = new AdsFile(200, "text/plain; charset=utf-8", AdsTxt, "public, max-age=60");

        var file = await GetAds(path);

        file.Status.ShouldBe(200);
        file.Body.ShouldBe(AdsTxt);
        file.ContentType.ShouldBe("text/plain; charset=utf-8");
        file.CacheControl.ShouldBe("public, max-age=60");
        _source.Calls.ShouldBeEmpty();
    }

    /// <summary>Crawlers read ads.txt on each host: a host of another language, or no site host at all, is not redirected.</summary>
    [Theory]
    [InlineData("en.news.example")]
    [InlineData("other.example")]
    public async Task AdsTxtIsServedOnAnyHostWithoutARedirect(string host)
    {
        _seo.Settings = Samples.SeoSettings(hosts: new() { ["ar"] = "news.example", ["en"] = "en.news.example" });
        _ads.AdsTxt = new AdsFile(200, "text/plain", "x", null);

        (await GetAds("ads.txt", host)).Status.ShouldBe(200);
    }

    [Fact]
    public async Task WithoutTheAdsServerAdsTxtIsNotFound()
    {
        _ads.AdsTxt = null;

        (await GetAds("ads.txt")).Status.ShouldBe(404);
        (await GetAds("ads.txt", withAds: false)).Status.ShouldBe(404);
    }

    [Fact]
    public async Task TheAdsServersNotFoundIsNotFound()
    {
        _ads.AdsTxt = new AdsFile(404, null, "", null);

        var file = await GetAds("ads.txt");

        file.Status.ShouldBe(404);
        file.Caching.ShouldBe(SiteCaching.Revalidate);
    }

    [Fact]
    public async Task AFailingAdsServerServesItsLastAdsTxtElse503()
    {
        _ads.Failure = new SiteSourceException("The Ads Server could not be reached.");
        var first = await GetAds("ads.txt");
        first.Status.ShouldBe(503);
        first.Caching.ShouldBe(SiteCaching.Never);

        var memory = new AdsMemory();
        _ads.Failure = null;
        _ads.AdsTxt = new AdsFile(200, "text/plain", "kept", null);
        (await Samples.Pages(_source, seo: _seo, ads: _ads, adsMemory: memory)
            .GetAsync(new SiteRequest("ads.txt") { Host = "news.example" }, TestContext.Current.CancellationToken)).Body.ShouldBe("kept");
        _ads.Failure = new SiteSourceException("The Ads Server answered 500.");

        var kept = await Samples.Pages(_source, seo: _seo, ads: _ads, adsMemory: memory)
            .GetAsync(new SiteRequest("ads.txt") { Host = "news.example" }, TestContext.Current.CancellationToken);

        kept.Status.ShouldBe(200);
        kept.Body.ShouldBe("kept");
    }
}
