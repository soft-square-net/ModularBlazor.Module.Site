using soft.square.net.WebApi.Modules.Site.UseCases;
using soft.square.net.WebApi.Modules.Site.UseCases.Brand;
using soft.square.net.WebApi.Modules.Site.UseCases.Formats;
using soft.square.net.WebApi.Modules.Site.UseCases.ModulePages;
using soft.square.net.WebApi.Modules.Site.UseCases.Pages;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;

namespace soft.square.net.WebApi.Modules.Site.UnitTests.Pages;

/// <summary>A tenant's logo, icon and stylesheet on the pages that have the site's header.</summary>
public sealed class BrandTests
{
    private const string Sheet = "<link rel=\"stylesheet\" class=\"site-frame\" href=\"/_brand/brand.css?v=1\">";
    private static readonly SiteBrand Fajr = new("/_brand/logo.svg?v=1", "/_brand/logo-dark.svg?v=1", "/_brand/favicon.svg?v=1", "/_brand/brand.css?v=1");

    private readonly FakeSource _source = new();
    private readonly FakeSeo _seo = new() { Settings = Samples.SeoSettings() };

    public BrandTests() => _source.Lists[("en", SiteListKind.All, null)] = Samples.List("en", 2);

    private Task<SiteResponse> Get(string path, SiteBrand? brand) =>
        Samples.Pages(_source, seo: _seo, brand: new FixedBrand(brand)).GetAsync(
            new SiteRequest(path, null, BaseUrl: "https://news.example") { Host = "news.example" }, TestContext.Current.CancellationToken);

    [Fact]
    public async Task AListPageShowsTheBrand()
    {
        var page = await Get("en/", Fajr);

        page.Status.ShouldBe(200);
        page.Body.ShouldContain("<a class=\"site-name\" href=\"/en/\"><img class=\"site-logo\" src=\"/_brand/logo.svg?v=1\" alt=\"\">");
        page.Body.ShouldContain("<span class=\"site-name\"><img class=\"site-logo\" src=\"/_brand/logo-dark.svg?v=1\" alt=\"\">");
        page.Body.ShouldContain("<link rel=\"icon\" href=\"/_brand/favicon.svg?v=1\">");
        // After every style of the page, so the brand has the last word.
        page.Body.LastIndexOf("</style>", StringComparison.Ordinal).ShouldBeLessThan(page.Body.IndexOf(Sheet, StringComparison.Ordinal));
        page.Body.ShouldContain(Sheet + "</head>");
    }

    [Fact]
    public async Task ADesignedPostShowsTheBrand()
    {
        _source.Publish(Samples.Post(path: "/en/news/a", language: "en"));
        _source.Views[("p1", SiteView.Page)] = "<!doctype html><html lang=\"en\"><head><title>t</title></head><body><main>d</main></body></html>";

        var page = await Get("en/news/a", Fajr);

        page.Body.ShouldContain(Sheet + "</head>");
        page.Body.ShouldContain("class=\"site-logo\"");
        page.ContentSecurityPolicy.ShouldBeNull(); // a designed page has none, and gets none
    }

    [Fact]
    public async Task WithoutABrandNothingChanges()
    {
        var plain = await Samples.Pages(_source, seo: _seo).GetAsync(
            new SiteRequest("en/", null, BaseUrl: "https://news.example") { Host = "news.example" }, TestContext.Current.CancellationToken);

        (await Get("en/", null)).ShouldBe(plain);
        plain.Body.ShouldNotContain("_brand");
        plain.Body.ShouldNotContain("site-logo");
    }

    [Fact]
    public async Task APageWithoutTheHeaderHasNoBrand()
    {
        var page = await Get("en/nothing/here", Fajr);

        page.Status.ShouldBe(404);
        page.Body.ShouldNotContain("_brand");
    }

    [Theory]
    [InlineData(DefaultTemplate.PageCsp)]
    [InlineData(DefaultTemplate.ListCsp)]
    [InlineData(SliderScript.ListCsp)]
    [InlineData(ModulePageHtml.Csp)]
    public void ThePolicyAllowsTheBrandsFilesAndKeepsTheRest(string csp)
    {
        var widened = SiteBrand.AllowOwnFiles(csp).Split("; ");

        foreach (var name in (string[])["style-src", "img-src", "font-src"])
            widened.Single(d => d.StartsWith(name + " ", StringComparison.Ordinal)).Split(' ').ShouldContain("'self'");
        var before = csp.Split("; ");
        foreach (var directive in before.Where(d => !d.StartsWith("style-src", StringComparison.Ordinal) && !d.StartsWith("img-src", StringComparison.Ordinal)
                     && !d.StartsWith("font-src", StringComparison.Ordinal)))
            widened.ShouldContain(directive);
        foreach (var source in before.Where(d => d.StartsWith("style-src", StringComparison.Ordinal)).SelectMany(d => d.Split(' ')))
            widened.Single(d => d.StartsWith("style-src", StringComparison.Ordinal)).Split(' ').ShouldContain(source);
    }

    [Fact]
    public void ANoneSourceIsReplacedAndNoPolicyStaysNone()
    {
        SiteBrand.AllowOwnFiles("default-src 'none'; font-src 'none'").ShouldBe("default-src 'none'; font-src 'self'; style-src 'self'; img-src 'self'");
    }

    private sealed class FixedBrand(SiteBrand? brand) : ISiteBrand
    {
        public SiteBrand? Current() => brand;
        public string? FileAt(string name) => null;
    }
}
