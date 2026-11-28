using soft.square.net.WebApi.Modules.Site.UseCases.Pages;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;

namespace soft.square.net.WebApi.Modules.Site.UnitTests.Pages;

public sealed class PostPageTests
{
    private readonly FakeSource _source = new();
    private readonly FakeState _state = new();

    private Task<SiteResponse> Get(string path, string? lang = null, string? accept = null) =>
        Samples.Pages(_source, _state).GetAsync(new SiteRequest(path, lang, accept, "https://news.example"), TestContext.Current.CancellationToken);

    [Fact]
    public async Task APostWithoutADesignGetsTheDefaultTemplateWithItsLinks()
    {
        _source.Publish(Samples.Post());

        var page = await Get("news/a-headline");

        page.Status.ShouldBe(200);
        page.Body.ShouldContain("<html lang=\"en\" dir=\"ltr\">");
        page.Body.ShouldContain("<link rel=\"canonical\" href=\"/news/a-headline\">");
        page.Body.ShouldContain("<link rel=\"amphtml\" href=\"/amp/p1/a-headline\">");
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
        page.Body.ShouldContain($"<link rel=\"canonical\" href=\"{SiteAddress.Encode("/أخبار/محلية/عنوان-الخبر")}\">");
        page.Body.ShouldContain($"href=\"/amp/p1/{Uri.EscapeDataString("عنوان-الخبر")}\"");
        _source.Calls.ShouldContain("resolve /أخبار/محلية/عنوان-الخبر");
        _source.Calls.ShouldContain("Page p1 ar");
    }

    [Fact]
    public async Task ADesignedPageIsServedAsTheRendererWroteIt()
    {
        _source.Publish(Samples.Post(language: "ar"));
        _source.Views[("p1", SiteView.Page)] = "<!doctype html><html><body>designed</body></html>";

        var page = await Get("news/a-headline");

        page.Body.ShouldBe("<!doctype html><html><body>designed</body></html>");
        page.ContentSecurityPolicy.ShouldBeNull();
        _source.Calls.ShouldContain("Page p1 ar");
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
    public async Task TheAskedLanguageStaysInTheLinksOfItsTranslation()
    {
        _source.Publish(Samples.Post(language: "ar"), "ar");

        var page = await Get("news/a-headline", lang: "ar");

        page.Body.ShouldContain("<link rel=\"canonical\" href=\"/news/a-headline?lang=ar\">");
        page.Body.ShouldContain("<link rel=\"amphtml\" href=\"/amp/p1/a-headline?lang=ar\">");
    }

    [Fact]
    public async Task AMovedAddressRedirectsForGoodEncodedWithTheLanguage()
    {
        _source.Addresses[("/news/old", "ar")] = new SiteResolution(SiteAddressStatus.Moved, "p1", "/news/جديد");

        var page = await Get("news/old", lang: "ar");

        page.Status.ShouldBe(301);
        page.Location.ShouldBe($"/news/{Uri.EscapeDataString("جديد")}?lang=ar");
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

    [Theory]
    [InlineData("")]
    [InlineData("news")]
    [InlineData("news/")]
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
