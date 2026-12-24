using soft.square.net.WebApi.Modules.Site.UseCases.Pages;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;

namespace soft.square.net.WebApi.Modules.Site.UnitTests.Pages;

/// <summary><c>/amp/{language}/…</c> with the tenant's AMP on and off, and the AMP addresses made before language folders.</summary>
public sealed class AmpTests
{
    private readonly FakeSource _source = new();
    private readonly FakeState _state = new();
    private readonly FakeSeo _seo = new() { Settings = Samples.SeoSettings(amp: true) };

    private Task<SiteResponse> Get(string path) =>
        Samples.Pages(_source, _state, seo: _seo).GetAsync(new SiteRequest(path, BaseUrl: "https://news.example"), TestContext.Current.CancellationToken);

    /// <summary>English at /en/news/hello, Arabic at /ar/news/مرحبا.</summary>
    private void Bilingual()
    {
        _source.Publish(Samples.Post(title: "Hello", path: "/en/news/hello", language: "en"));
        var arabic = Samples.Post(title: "مرحبا", path: "/ar/news/مرحبا", language: "ar");
        _source.Addresses[("/ar/news/مرحبا", null)] = new SiteResolution(SiteAddressStatus.Found, "p1", Culture: "ar", Post: arabic);
    }

    [Fact]
    public async Task KeywordLinksToTagPagesGetTheLanguageFolder()
    {
        Bilingual();
        _source.Views[("p1", SiteView.Amp)] = "<html amp><head></head><body>"
            + "<a href=\"/tags/metro\" class=\"keyword-link\" data-concept-id=\"1\">metro</a>"
            + "<a href=\"/tags/metro\" class=\"menu\">menu</a>"
            + "<a href=\"https://www.wikidata.org/wiki/Q1\" class=\"keyword-link\">Cairo</a></body></html>";

        var page = await Get("amp/en/news/hello");

        page.Body.ShouldContain("<a href=\"/en/tags/metro\" class=\"keyword-link\" data-concept-id=\"1\">metro</a>");
        page.Body.ShouldContain("<a href=\"/tags/metro\" class=\"menu\">menu</a>");
        page.Body.ShouldContain("<a href=\"https://www.wikidata.org/wiki/Q1\" class=\"keyword-link\">Cairo</a>");
    }

    [Fact]
    public async Task AnEditorsKeywordLinkGoesToTheTagPageOnTheAmpPageToo()
    {
        Bilingual();
        _source.Views[("p1", SiteView.Amp)] = "<html amp><head></head><body><p><a href=\"/tags/12\">the port</a></p></body></html>";

        (await Get("amp/en/news/hello")).Body.ShouldContain("<p><a href=\"/en/tags/12\">the port</a></p>");
    }

    [Fact]
    public async Task TheLanguagesAddressServesTheAmpDesign()
    {
        Bilingual();
        _source.Views[("p1", SiteView.Amp)] = "<html amp><head></head><body>amp</body></html>";

        var page = await Get("amp/en/news/hello");

        page.Status.ShouldBe(200);
        page.Body.ShouldStartWith("<html amp><head><script type=\"application/ld+json\">");
        // No visible trail on AMP pages: they allow no inline style.
        page.Body.ShouldEndWith("</head><body>amp</body></html>");
        _source.Calls.ShouldContain("resolve /en/news/hello");
        _source.Calls.ShouldContain("Amp p1 en");
    }

    [Fact]
    public async Task WithoutADesignTheDefaultAmpPageIsInTheAddressesLanguage()
    {
        Bilingual();

        var page = await Get("amp/ar/news/مرحبا");

        page.Status.ShouldBe(200);
        page.Body.ShouldContain("<html amp lang=\"ar\" dir=\"rtl\">");
        page.Body.ShouldContain($"<link rel=\"canonical\" href=\"https://news.example{SiteAddress.Encode("/ar/news/مرحبا")}\">");
        page.Body.ShouldContain("<style amp-boilerplate>");
        page.Body.ShouldNotContain("rel=\"amphtml\"");
        page.Body.ShouldNotContain("site-crumbs");
        page.ContentSecurityPolicy.ShouldBe(DefaultTemplate.AmpCsp);
    }

    [Fact]
    public async Task AMovedAddressGoesToTheAmpPageOfWhereItWent()
    {
        _source.Addresses[("/en/news/old", null)] = new SiteResolution(SiteAddressStatus.Moved, "p1", "/en/news/hello");

        var page = await Get("amp/en/news/old");

        page.Status.ShouldBe(301);
        page.Location.ShouldBe("/amp/en/news/hello");
    }

    [Fact]
    public async Task AmpOffAnswers301ToThePageAndAsksNothing()
    {
        _seo.Settings = Samples.SeoSettings(amp: false);

        var page = await Get("amp/ar/news/مرحبا");

        page.Status.ShouldBe(301);
        page.Location.ShouldBe(SiteAddress.Encode("/ar/news/مرحبا"));
        _source.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task WithoutModuleSeoAmpIsOff()
    {
        _seo.Settings = null;

        (await Get("amp/en/news/hello")).Location.ShouldBe("/en/news/hello");
    }

    [Fact]
    public async Task ADesignedPageLinksTheLanguageFolderAmpAddress()
    {
        Bilingual();
        // ContentDesigner writes the AMP address made before language folders.
        _source.Views[("p1", SiteView.Page)] =
            "<!doctype html><html><head><link rel=\"amphtml\" href=\"https://news.example/amp/p1/p1\"></head><body>d</body></html>";

        var english = await Get("en/news/hello");
        var arabic = await Get("ar/news/مرحبا");

        english.Body.ShouldContain("<link rel=\"amphtml\" href=\"https://news.example/amp/en/news/hello\">");
        english.Body.ShouldNotContain("/amp/p1/");
        arabic.Body.ShouldContain("<link rel=\"amphtml\" href=\"https://news.example/amp/ar/news/" + Uri.EscapeDataString("مرحبا") + "\">");
        arabic.Body.ShouldNotContain("/amp/p1/");
    }

    [Fact]
    public async Task ADesignedPageWithoutAnAmpLinkGetsOne()
    {
        _source.Publish(Samples.Post(path: "/en/news/hello", language: "en"));
        _source.Views[("p1", SiteView.Page)] = "<!doctype html><html><head><title>t</title></head><body>d</body></html>";

        (await Get("en/news/hello")).Body.ShouldContain("<link rel=\"amphtml\" href=\"https://news.example/amp/en/news/hello\"><script");
    }

    [Fact]
    public async Task AmpOffTakesTheAmphtmlLinkOutOfADesignedPage()
    {
        _seo.Settings = Samples.SeoSettings(amp: false);
        _source.Publish(Samples.Post(path: "/en/news/hello", language: "en"));
        _source.Views[("p1", SiteView.Page)] =
            "<!doctype html><html><head><link rel=\"canonical\" href=\"/en/news/hello\"><link rel=\"amphtml\" href=\"/amp/en/news/hello\"></head><body>d</body></html>";

        var page = await Get("en/news/hello");

        page.Body.ShouldNotContain("amphtml");
        page.Body.ShouldContain("<link rel=\"canonical\" href=\"/en/news/hello\">");
    }

    [Theory]
    [InlineData(true, "/amp/en/news/hello")]
    [InlineData(false, "/en/news/hello")]
    public async Task AnAmpAddressMadeBeforeLanguageFoldersGoesToThePosts(bool amp, string location)
    {
        _seo.Settings = Samples.SeoSettings(amp: amp);
        _source.Posts[("p1", null)] = Samples.Post(path: "/en/news/hello", language: "en");

        var page = await Get("amp/p1/hello");

        page.Status.ShouldBe(301);
        page.Location.ShouldBe(location);
    }

    [Fact]
    public async Task ATakenDownPostsOldAmpAddressIsGoneAndAnUnknownOnesNotFound()
    {
        _state.Gone.Add("p9");

        (await Get("amp/p9/hello")).Status.ShouldBe(410);
        (await Get("amp/p8/hello")).Status.ShouldBe(404);
    }

    [Fact]
    public async Task ARecordThatCannotBeReadIsA503()
    {
        _state.Failure = new InvalidOperationException("the database is down");

        (await Get("amp/p9/hello")).Status.ShouldBe(503);
    }

    [Fact]
    public async Task AnAmpRendererErrorIsA503()
    {
        Bilingual();
        _source.ViewFailure = new SiteSourceException("ContentDesigner answered 502.");

        (await Get("amp/en/news/hello")).Status.ShouldBe(503);
    }
}
