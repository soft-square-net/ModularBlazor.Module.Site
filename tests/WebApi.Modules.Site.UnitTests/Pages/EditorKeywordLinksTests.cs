using soft.square.net.WebApi.Modules.Site.UseCases.Pages;

namespace soft.square.net.WebApi.Modules.Site.UnitTests.Pages;

/// <summary>
/// Keyword links made in the rich text editor: stored as <c>/tags/{id}</c>, on the page the tag page in its language; asked for
/// without a language, a redirect there.
/// </summary>
public sealed class EditorKeywordLinksTests
{
    private const string Stored = "<p>من <a href=\"/tags/12\">ميناء <strong>الإسكندرية</strong></a> اليوم</p>";

    [Theory]
    [InlineData("/tags", "/ar/tags/12")]
    [InlineData("/topics", "/ar/topics/12")] // the tenant's own prefix, also when it changed after the text was written
    public void TheLinkGetsTheLanguageAndTheTenantsPrefix(string prefix, string address) =>
        PageInjection.LocalizeKeywordLinks(Stored, prefix, "ar")
            .ShouldBe($"<p>من <a href=\"{address}\">ميناء <strong>الإسكندرية</strong></a> اليوم</p>");

    [Fact]
    public void WithoutTagPagesTheWordsStay() =>
        PageInjection.LocalizeKeywordLinks(Stored, null, "ar").ShouldBe("<p>من ميناء <strong>الإسكندرية</strong> اليوم</p>");

    [Theory]
    [InlineData("<a href=\"/tags/12\" class=\"menu\">menu</a>")] // the design's own link
    [InlineData("<a href=\"/tags/metro\">typed by hand</a>")]
    [InlineData("<a href=\"/en/tags/12\">typed by hand</a>")]
    [InlineData("<a href=\"https://example.com/tags/12\">elsewhere</a>")]
    public void OtherLinksStay(string html) => PageInjection.LocalizeKeywordLinks(html, "/tags", "ar").ShouldBe(html);

    [Fact]
    public void LinksOfBothKindsOnOnePage() =>
        PageInjection.LocalizeKeywordLinks("<a href=\"/tags/12\">a</a><a href=\"/tags/metro\" class=\"keyword-link\">b</a>", "/tags", "en")
            .ShouldBe("<a href=\"/en/tags/12\">a</a><a href=\"/en/tags/metro\" class=\"keyword-link\">b</a>");

    [Theory]
    [InlineData("tags/12", null, "/ar/tags/12")] // the default language
    [InlineData("tags/12", "en", "/en/tags/12")]
    [InlineData("tags/metro", null, "/ar/tags/metro")]
    public async Task AskedForWithoutALanguageItRedirects(string path, string? language, string location)
    {
        var answer = await Samples.Pages(new FakeSource(), new FakeState(), seo: new FakeSeo { Settings = Samples.SeoSettings() })
            .GetAsync(new SiteRequest(path, language, BaseUrl: "https://news.example"), TestContext.Current.CancellationToken);

        answer.Status.ShouldBe(301);
        answer.Location.ShouldBe(location);
    }
}
