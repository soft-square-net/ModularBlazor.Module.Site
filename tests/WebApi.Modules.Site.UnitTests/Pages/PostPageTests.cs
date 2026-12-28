using soft.square.net.WebApi.Modules.Site.UseCases;
using soft.square.net.WebApi.Modules.Site.UseCases.Pages;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;

namespace soft.square.net.WebApi.Modules.Site.UnitTests.Pages;

public sealed class PostPageTests
{
    private readonly FakeSource _source = new();
    private readonly FakeState _state = new();
    private readonly FakeSeo _seo = new();

    private Task<SiteResponse> Get(string path, string? lang = null, string? accept = null) =>
        Samples.Pages(_source, _state, seo: _seo).GetAsync(new SiteRequest(path, lang, accept, "https://news.example"), TestContext.Current.CancellationToken);

    [Fact]
    public async Task APostWithoutADesignGetsTheDefaultTemplateWithItsLinks()
    {
        _source.Publish(Samples.Post());

        var page = await Get("news/a-headline");

        page.Status.ShouldBe(200);
        page.Body.ShouldContain("<html lang=\"en\" dir=\"ltr\">");
        page.Body.ShouldContain("<link rel=\"canonical\" href=\"https://news.example/news/a-headline\">");
        // The tenant's AMP is off (Module.Seo's starter).
        page.Body.ShouldNotContain("amphtml");
        page.Body.ShouldContain("<h1>A headline</h1>");
        page.Body.ShouldContain("In short.");
        page.Body.ShouldContain("Published: <time datetime=\"2026-11-28T10:30:00+00:00\"");
        page.ContentSecurityPolicy.ShouldBe(DefaultTemplate.PageCsp);
    }

    [Fact]
    public async Task AnArabicPostIsRightToLeftWithEncodedLinks()
    {
        _source.Publish(Samples.Post(title: "عنوان الخبر", path: "/أخبار/محلية/عنوان-الخبر"));

        var page = await Get("أخبار/محلية/عنوان-الخبر");

        page.Body.ShouldContain("<html lang=\"ar\" dir=\"rtl\">");
        page.Body.ShouldContain("تاريخ النشر");
        page.Body.ShouldContain($"<link rel=\"canonical\" href=\"https://news.example{SiteAddress.Encode("/أخبار/محلية/عنوان-الخبر")}\">");
        _source.Calls.ShouldContain("resolve /أخبار/محلية/عنوان-الخبر");
        _source.Calls.ShouldContain("Page p1 ar");
    }

    [Fact]
    public async Task ADesignedPageIsServedAsTheRendererWroteIt()
    {
        _source.Publish(Samples.Post(language: "ar"));
        _source.Views[("p1", SiteView.Page)] = "<!doctype html><html><body>designed</body></html>";

        var page = await Get("news/a-headline");

        // As the renderer wrote it, between the site's header and breadcrumbs and its footer.
        page.Body.ShouldContain("<body><header class=\"site-head\">");
        page.Body.ShouldContain("</header><nav class=\"site-crumbs\" aria-label=\"مسار التنقل\"");
        page.Body.ShouldContain("</nav>designed<footer class=\"site-foot\">");
        page.Body.ShouldEndWith("</footer></body></html>");
        page.ContentSecurityPolicy.ShouldBeNull();
        _source.Calls.ShouldContain("Page p1 ar");
    }

    [Fact]
    public async Task WithTheFrameOffADesignStandsAsItWasDrawn()
    {
        _source.Publish(Samples.Post(language: "ar"));
        _source.Views[("p1", SiteView.Page)] = "<!doctype html><html><body>designed</body></html>";

        var page = await Samples.Pages(_source, _state, new SiteOptions { CacheSeconds = 0, PostFrame = false }, seo: _seo)
            .GetAsync(new SiteRequest("news/a-headline", BaseUrl: "https://news.example"), TestContext.Current.CancellationToken);

        page.Body.ShouldContain("<body><nav class=\"site-crumbs\"");
        page.Body.ShouldEndWith("</nav>designed</body></html>");
        page.Body.ShouldNotContain("site-head");
    }

    [Fact]
    public async Task TheAmpPageHasNoFrame()
    {
        _seo.Settings = Samples.SeoSettings(amp: true);
        _source.Publish(Samples.Post(path: "/en/news/a-headline", language: "en"));

        var page = await Get("amp/en/news/a-headline");

        page.Status.ShouldBe(200);
        page.Body.ShouldNotContain("site-head");
        page.Body.ShouldNotContain("site-foot");
    }

    [Fact]
    public async Task ARendererErrorIsA503AndNeverTheDefaultTemplate()
    {
        _source.Publish(Samples.Post());
        _source.ViewFailure = new SiteSourceException("ContentDesigner answered 500.");

        var page = await Get("news/a-headline");

        page.Status.ShouldBe(503);
        page.Caching.ShouldBe(SiteCaching.Never);
        page.Body.ShouldNotContain("A headline");
    }

    [Fact]
    public async Task ASourceWithoutThePostAsksForIt()
    {
        var post = Samples.Post(language: "fr");
        _source.Posts[("p1", "fr")] = post;
        // As Readers answers: the id and the culture, no post.
        _source.Addresses[("/news/a-headline", null)] = new SiteResolution(SiteAddressStatus.Found, "p1", Culture: "fr");

        var page = await Get("news/a-headline");

        page.Status.ShouldBe(200);
        page.Body.ShouldContain("lang=\"fr\"");
    }

    [Fact]
    public async Task WithAmpOnTheDefaultTemplateLinksTheAmpPageInTheLanguageFolder()
    {
        _seo.Settings = Samples.SeoSettings(amp: true);
        _source.Publish(Samples.Post(path: "/en/news/a-headline", language: "en"));

        var page = await Get("en/news/a-headline");

        page.Body.ShouldContain("<link rel=\"amphtml\" href=\"https://news.example/amp/en/news/a-headline\">");
    }

    [Fact]
    public async Task ATranslatedPostLinksItsLanguagesWithHreflangAndASwitcher()
    {
        _source.Publish(Samples.Post(path: "/ar/news/مرحبا", language: "ar").WithAddresses(("ar", "/ar/news/مرحبا"), ("en", "/en/news/hello")));

        var page = await Get("ar/news/مرحبا");

        var arabic = "https://news.example" + SiteAddress.Encode("/ar/news/مرحبا");
        page.Body.ShouldContain($"<link rel=\"alternate\" hreflang=\"ar\" href=\"{arabic}\">");
        page.Body.ShouldContain("<link rel=\"alternate\" hreflang=\"en\" href=\"https://news.example/en/news/hello\">");
        page.Body.ShouldContain($"<link rel=\"alternate\" hreflang=\"x-default\" href=\"{arabic}\">");
        page.Body.ShouldContain("<a href=\"https://news.example/en/news/hello\" hreflang=\"en\" lang=\"en\">English</a>");
    }

    /// <summary>A post's own language comes first in its addresses; the header keeps the site's order, as on the home page.</summary>
    [Fact]
    public async Task TheSwitcherKeepsTheSitesOrderOfLanguages()
    {
        _source.Publish(Samples.Post(path: "/en/news/hello", language: "en").WithAddresses(("en", "/en/news/hello"), ("ar", "/ar/news/x")));

        var page = await Get("en/news/hello");

        page.Body.ShouldContain("<ul><li><a href=\"https://news.example/ar/news/x\" hreflang=\"ar\" lang=\"ar\">العربية</a></li><li><span aria-current=\"true\" lang=\"en\">English</span>");
        page.Body.ShouldContain("hreflang=\"x-default\" href=\"https://news.example/en/news/hello\"");
    }

    [Fact]
    public async Task AMovedAddressRedirectsForGoodToContentsLocation()
    {
        // Content answers ?lang= with the address in that language's folder: the location says it all.
        _source.Addresses[("/news/old", "ar")] = new SiteResolution(SiteAddressStatus.Moved, "p1", "/ar/news/جديد");

        var page = await Get("news/old", lang: "ar");

        page.Status.ShouldBe(301);
        page.Location.ShouldBe($"/ar/news/{Uri.EscapeDataString("جديد")}");
        page.Caching.ShouldBe(SiteCaching.Revalidate);
    }

    [Theory]
    [InlineData("https://evil.example/x")]
    [InlineData("//evil.example/x")]
    [InlineData("/\\evil.example")]
    [InlineData("/news/x\r\nSet-Cookie: a=1")]
    [InlineData("/news/../x")]
    public async Task ARedirectNeverLeavesTheSite(string location)
    {
        _source.Addresses[("/news/old", null)] = new SiteResolution(SiteAddressStatus.Moved, "p1", location);

        var page = await Get("news/old");

        page.Status.ShouldBe(503);
        page.Location.ShouldBeNull();
    }

    [Fact]
    public async Task AMoveToItselfIsNotFound()
    {
        _source.Addresses[("/news/old", null)] = new SiteResolution(SiteAddressStatus.Moved, "p1", "/news/old");

        (await Get("news/old")).Status.ShouldBe(404);
    }

    [Fact]
    public async Task ATakenDownPostIsGoneInTheReadersLanguage()
    {
        _source.Addresses[("/news/old", null)] = new SiteResolution(SiteAddressStatus.Gone, "p1");

        var page = await Get("news/old", accept: "ar-EG,ar;q=0.9,en;q=0.8");

        page.Status.ShouldBe(410);
        page.Body.ShouldContain("dir=\"rtl\"");
        page.Body.ShouldContain("لم تعد متاحة");
        page.VariesByLanguage.ShouldBeTrue();
    }

    [Fact]
    public async Task AGonePostSaysWhyInTheReadersLanguage()
    {
        _source.Addresses[("/news/old", null)] = new SiteResolution(SiteAddressStatus.Gone, "p1") { GoneReason = "takedown" };
        _source.Addresses[("/news/older", null)] = new SiteResolution(SiteAddressStatus.Gone, "p2") { GoneReason = "unpublished" };

        var takedown = await Get("news/old", accept: "ar");
        takedown.Status.ShouldBe(410);
        takedown.Body.ShouldContain("تم سحب هذه الصفحة.");
        (await Get("news/older", accept: "ar")).Body.ShouldContain("لم تعد هذه الصفحة منشورة.");
        (await Get("news/old", accept: "en")).Body.ShouldContain("This page was taken down.");
    }

    [Fact]
    public async Task ACorrectedPostShowsWhenItWasCorrectedAndAnUncorrectedOneDoesNot()
    {
        _source.Addresses[("/news/a-headline", null)] = new SiteResolution(SiteAddressStatus.Found, "p1", Culture: "ar",
            Post: Samples.Post(language: "ar") with { CorrectedAt = new DateTimeOffset(2026, 12, 20, 9, 30, 0, TimeSpan.Zero) });
        _source.Addresses[("/news/plain", null)] = new SiteResolution(SiteAddressStatus.Found, "p2", Culture: "ar",
            Post: Samples.Post(language: "ar"));

        var corrected = await Get("news/a-headline");
        corrected.Status.ShouldBe(200);
        corrected.Body.ShouldContain("data-correction");
        corrected.Body.ShouldContain("تم تصحيح هذا الخبر بتاريخ 2026-12-20");
        (await Get("news/plain")).Body.ShouldNotContain("data-correction");
    }

    [Theory]
    [InlineData("news")]
    [InlineData("news//a")]
    [InlineData("news/../a")]
    [InlineData("news/a\nb")]
    public async Task WhatCannotBeAnAddressIsNotAskedFor(string path)
    {
        (await Get(path)).Status.ShouldBe(404);
        _source.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task AnUnknownAddressIsNotFound() => (await Get("news/nothing")).Status.ShouldBe(404);

    [Fact]
    public async Task ASourceThatIsDownIsA503()
    {
        _source.Failure = new SiteSourceException("Content could not be reached.");

        (await Get("news/a-headline")).Status.ShouldBe(503);
    }

    [Fact]
    public async Task ALanguageThatIsNotATagIsIgnored()
    {
        _source.Publish(Samples.Post());

        (await Get("news/a-headline", lang: "en\"><script>")).Status.ShouldBe(200);
        _source.Calls.ShouldContain("resolve /news/a-headline");
    }
}
