using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using soft.square.net.WebApi.Modules.Site.UseCases;
using soft.square.net.WebApi.Modules.Site.UseCases.Caching;
using soft.square.net.WebApi.Modules.Site.UseCases.Pages;
using soft.square.net.WebApi.Modules.Site.UseCases.Seo;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;

namespace soft.square.net.WebApi.Modules.Site.UnitTests.Pages;

/// <summary>Language folders, <c>/</c>, Module.Seo's manual redirects and the primary host.</summary>
public sealed class AddressRulesTests
{
    private readonly FakeSource _source = new();
    private readonly FakeState _state = new();
    private readonly FakeSeo _seo = new();

    private Task<SiteResponse> Get(string path, string? host = "news.example", string? query = null, string? lang = null,
        SiteOptions? options = null) =>
        Samples.Pages(_source, _state, options, seo: _seo)
            .GetAsync(new SiteRequest(path, lang, BaseUrl: "https://news.example") { Host = host, Query = query },
                TestContext.Current.CancellationToken);

    [Fact]
    public async Task TheRootGoesToTheProfilesFirstLanguage()
    {
        var root = await Get("");

        root.Status.ShouldBe(301);
        root.Location.ShouldBe("/ar/");
        root.Caching.ShouldBe(SiteCaching.Revalidate);
    }

    [Fact]
    public async Task WithoutModuleSeoTheRootGoesToTheDefaultCulture()
    {
        _seo.Settings = null;

        (await Get("", options: new SiteOptions { CacheSeconds = 0, DefaultCulture = "en", Languages = "ar,en" })).Location.ShouldBe("/en/");
        (await Get("", options: new SiteOptions { CacheSeconds = 0, DefaultCulture = "fr", Languages = "ar,en" })).Location.ShouldBe("/ar/");
    }

    [Fact]
    public async Task TheRootWithLangGoesToThatLanguage() => (await Get("", lang: "en")).Location.ShouldBe("/en/");

    [Fact]
    public async Task TheRootOnALanguagesOwnHostGoesToThatLanguage()
    {
        _seo.Settings = Samples.SeoSettings(hosts: new() { ["ar"] = "news.example", ["en"] = "en.news.example" });

        (await Get("", host: "en.news.example")).Location.ShouldBe("/en/");
    }

    [Theory]
    [InlineData("en", "/en/")]
    [InlineData("EN/", "/en/")]
    [InlineData("en/politics/", "/en/politics")]
    [InlineData("En/tags/metro", "/en/tags/metro")]
    [InlineData("en/news/a-headline/", "/en/news/a-headline")]
    public async Task AFolderIsWrittenOneWay(string path, string location)
    {
        var page = await Get(path);

        page.Status.ShouldBe(301);
        page.Location.ShouldBe(location);
        _source.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task APageOfALanguageOnAnotherHostGoesToThatLanguagesHost()
    {
        _seo.Settings = Samples.SeoSettings(hosts: new() { ["ar"] = "news.example", ["en"] = "en.news.example" });

        var page = await Get("en/news/a-headline", host: "news.example", query: "x=1");

        page.Status.ShouldBe(301);
        page.Location.ShouldBe("https://en.news.example/en/news/a-headline?x=1");
        _source.Calls.ShouldBeEmpty();
        (await Get("en/news/a-headline", host: "en.news.example")).Status.ShouldBe(404); // there: asked of Content
    }

    [Fact]
    public async Task AnyOtherHostGoesToThePrimaryHost()
    {
        var page = await Get("ar/news/" + "خبر", host: "old-news.example");

        page.Location.ShouldBe("https://news.example/ar/news/" + Uri.EscapeDataString("خبر"));
        (await Get("robots.txt", host: "old-news.example")).Location.ShouldBe("https://news.example/robots.txt");
        (await Get("amp/en/news/x", host: "old-news.example")).Location.ShouldBe("https://news.example/amp/en/news/x");
    }

    [Theory]
    [InlineData("http://news.example:5280", "http://news.example:5280")]
    [InlineData("https://news.example", "http://news.example")]
    [InlineData("http://other.example:5280", "http://news.example")]
    [InlineData(null, "http://news.example")]
    public void TheSitesHostKeepsThePortOfTheSitesAddress(string? baseUrl, string origin)
    {
        // Module.Seo's hosts carry no port: a language link without it asks port 80.
        var request = new SiteRequest("ar/", BaseUrl: baseUrl) { Host = "news.example:5280", Scheme = "http" };

        SiteUrls.OnHost(request, "news.example").ShouldBe(origin);
    }

    [Fact]
    public async Task AnotherHostGoesToThePrimaryHostOnTheSitesPort()
    {
        var page = await Samples.Pages(_source, _state, seo: _seo).GetAsync(
            new SiteRequest("robots.txt", BaseUrl: "http://news.example:5280") { Host = "old-news.example:5280", Scheme = "http" },
            TestContext.Current.CancellationToken);

        page.Location.ShouldBe("http://news.example:5280/robots.txt");
    }

    [Fact]
    public async Task CrawlFilesAreServedOnEachOfTheSitesHosts()
    {
        _seo.Settings = Samples.SeoSettings(hosts: new() { ["ar"] = "news.example", ["en"] = "en.news.example" });
        _seo.Files["robots.txt"] = new SeoFile(200, "text/plain; charset=utf-8", "User-agent: *\n", "public, max-age=3600");

        (await Get("robots.txt", host: "en.news.example")).Status.ShouldBe(200);
        (await Get("robots.txt", host: "news.example")).Status.ShouldBe(200);
    }

    [Fact]
    public async Task NothingMovesWithoutAPrimaryHost()
    {
        _seo.Settings = Samples.SeoSettings(primaryHost: null);

        (await Get("", host: "anything.example")).Location.ShouldBe("/ar/");
    }

    [Fact]
    public async Task AManualRedirectAnswersItsStatus()
    {
        _seo.Redirects.Add(new SeoRedirect("/old-section", "/ar/أخبار", 301));
        _seo.Redirects.Add(new SeoRedirect("/promo", "https://shop.example/sale?a=1", 302));
        _seo.Redirects.Add(new SeoRedirect("/gone", null, 410));

        var moved = await Get("old-section/");
        moved.Status.ShouldBe(301);
        moved.Location.ShouldBe("/ar/" + Uri.EscapeDataString("أخبار"));
        moved.Caching.ShouldBe(SiteCaching.Revalidate);

        var found = await Get("promo", query: "utm=x");
        found.Status.ShouldBe(302);
        found.Location.ShouldBe("https://shop.example/sale?a=1");

        (await Get("gone")).Status.ShouldBe(410);
        _source.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task ARedirectWithAQueryMatchesOnlyThatQuery()
    {
        _seo.Redirects.Add(new SeoRedirect("/article.php?id=5", "/en/news/five", 301));
        _seo.Redirects.Add(new SeoRedirect("/?p=12", "/en/news/twelve", 301));

        (await Get("article.php", query: "id=5")).Location.ShouldBe("/en/news/five");
        (await Get("article.php", query: "id=6")).Status.ShouldBe(404);
        (await Get("", query: "p=12")).Location.ShouldBe("/en/news/twelve");
        (await Get("")).Location.ShouldBe("/ar/");
    }

    [Fact]
    public async Task ARedirectThatLeavesTheSiteBadlyIsIgnored()
    {
        _seo.Redirects.Add(new SeoRedirect("/x", "javascript:alert(1)", 301));
        _seo.Redirects.Add(new SeoRedirect("/y", "//evil.example", 301));

        (await Get("x/y")).Status.ShouldBe(404);
        (await Get("y/z")).Status.ShouldBe(404);
        new RedirectTable(_seo.Redirects).Count.ShouldBe(0);
    }

    [Fact]
    public async Task RedirectsAreKeptUntilTheSettingsVersionChanges()
    {
        var clock = new TestClock();
        var options = new SiteOptions { CacheSeconds = 60 };
        var cache = new SiteCache(new Monitor<SiteOptions>(options), clock, NullLogger<SiteCache>.Instance);
        _seo.Redirects.Add(new SeoRedirect("/old", "/en/one", 301));
        Task<SiteResponse> Ask() => Samples.Pages(_source, _state, options, seo: _seo, cache: cache, clock: clock)
            .GetAsync(new SiteRequest("old") { Host = "news.example" }, TestContext.Current.CancellationToken);

        (await Ask()).Location.ShouldBe("/en/one");
        _seo.Redirects[0] = new SeoRedirect("/old", "/en/two", 301);
        (await Ask()).Location.ShouldBe("/en/one"); // the settings and redirects are kept

        // A new policy version, once the settings are read again, drops the redirects at once.
        _seo.Settings = Samples.SeoSettings(version: 8);
        clock.Advance(TimeSpan.FromSeconds(61));
        (await Ask()).Location.ShouldBe("/en/two");
        _seo.Calls.Count(c => c == "redirects").ShouldBe(2);
    }

    [Fact]
    public async Task WhenModuleSeoFailsItsLastSettingsAreUsedAndItIsAskedAgainLater()
    {
        var clock = new TestClock();
        var options = new SiteOptions { CacheSeconds = 0 };
        var memory = new SeoMemory();
        _seo.Settings = Samples.SeoSettings(amp: true);
        Task<SiteResponse> Ask() => new SitePages(_source, _state, new DefaultTemplate(new RichTextSanitizer()), new Monitor<SiteOptions>(options),
                NullLogger<SitePages>.Instance, FixedFormats.Off,
                new SiteSeoReader(_seo, new SiteCache(new Monitor<SiteOptions>(options), clock, NullLogger<SiteCache>.Instance), _state,
                    new TestTenant(), new Monitor<SiteOptions>(options),
                    new ServiceCollection().BuildServiceProvider(), memory, clock,
                    NullLogger<SiteSeoReader>.Instance))
            .GetAsync(new SiteRequest("amp/en/news/x"), TestContext.Current.CancellationToken);

        (await Ask()).Status.ShouldBe(404); // AMP on: asked of Content
        _seo.Failure = new SiteSourceException("Module.Seo answered 500.");
        (await Ask()).Status.ShouldBe(404); // still on, from its last answer
        int Asked() => _seo.Calls.Count(c => c == "settings");
        var asked = Asked();
        (await Ask()).Status.ShouldBe(404);
        Asked().ShouldBe(asked); // not asked again within 10 s
        clock.Advance(TimeSpan.FromSeconds(11));
        await Ask();
        Asked().ShouldBe(asked + 1);
    }
}
