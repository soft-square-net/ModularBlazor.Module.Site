using System.Text.Json;
using soft.square.net.WebApi.Modules.Site.UseCases;
using soft.square.net.WebApi.Modules.Site.UseCases.ModulePages;
using soft.square.net.WebApi.Modules.Site.UseCases.Pages;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;

namespace soft.square.net.WebApi.Modules.Site.UnitTests.Pages;

/// <summary>Pages a module serves through <c>Site:ModulePages:*</c>: the address, the frame and the checks on what the module sends.</summary>
public sealed class ModulePagesTests
{
    private sealed class FakeModule : IModulePagesSource
    {
        public bool Failing { get; set; }
        public List<string> Asked { get; } = [];

        public Task<ModulePage?> GetAsync(ModulePagesOptions options, string language, string folder, string path, string query, int page, CancellationToken ct)
        {
            Asked.Add($"{language}|{folder}|{path}|{query}|{page}");
            if (Failing) throw new SiteSourceException("The module answered 500.");
            if (path is not ("" or "12")) return Task.FromResult<ModulePage?>(null);
            return Task.FromResult<ModulePage?>(ModulePage.Parse(path == "" ? ListJson : DetailJson));
        }
    }

    private const string ListJson = """
        { "title": "عقارات", "description": "بحث", "html": "<ul class=\"re-list\"><li><a href=\"/ar/properties/12\">شقة</a></li></ul>",
          "next": "?page=2", "previous": null }
        """;

    private const string DetailJson = """
        { "title": "شقة <b>", "html": "<section class=\"re-detail\">تفاصيل</section>", "canonical": "/12", "noindex": false,
          "breadcrumbs": [ { "name": "شقة", "path": "/12" } ],
          "jsonLd": [ { "@type": "Apartment", "name": "</script><script>alert(1)</script>" } ] }
        """;

    private readonly FakeSource _source = new();
    private readonly FakeModule _module = new();

    private Task<SiteResponse> Get(string path, string? query = null, string? page = null, bool enabled = true) =>
        Samples.Pages(_source, modulePages: _module, options: new SiteOptions
        {
            CacheSeconds = 0,
            ModulePages = { ["realestate"] = new ModulePagesOptions { Enabled = enabled, Prefix = "properties", Api = "api/realestate/public/pages",
                Titles = { ["ar"] = "العقارات", ["en"] = "Properties" } } },
        }).GetAsync(new SiteRequest(path, BaseUrl: "https://news.example") { Host = "news.example", Query = query, Page = page }, TestContext.Current.CancellationToken);

    [Fact]
    public async Task The_modules_page_sits_in_sites_frame_right_to_left_in_arabic()
    {
        var page = await Get("ar/properties");

        page.Status.ShouldBe(200);
        page.Body.ShouldContain("dir=\"rtl\"");
        page.Body.ShouldContain("<title>عقارات</title>");
        page.Body.ShouldContain("<a href=\"/ar/properties\">العقارات</a>");
        page.Body.ShouldContain("class=\"re-list\"");
        page.Body.ShouldContain("<link rel=\"next\" href=\"https://news.example/ar/properties?page=2\">");
        page.ContentSecurityPolicy.ShouldBe(ModulePageHtml.Csp);
        _module.Asked.ShouldBe(["ar|/ar/properties|||1"]);
    }

    [Fact]
    public async Task A_detail_page_has_its_canonical_address_breadcrumbs_and_safe_json_ld()
    {
        var page = await Get("ar/properties/12");

        page.Status.ShouldBe(200);
        page.Body.ShouldContain("<title>شقة &lt;b&gt;</title>");
        page.Body.ShouldContain("<link rel=\"canonical\" href=\"https://news.example/ar/properties/12\">");
        page.Body.ShouldContain("\"@type\":\"BreadcrumbList\"");
        page.Body.ShouldNotContain("</script><script>alert");
    }

    [Fact]
    public async Task The_page_number_and_query_reach_the_module_without_sites_own_parameters()
    {
        await Get("en/properties", query: "lang=en&city=cairo&page=3", page: "3");

        _module.Asked.ShouldBe(["en|/en/properties||city=cairo|3"]);
    }

    [Theory]
    [InlineData("EN/properties", "/en/properties")]
    [InlineData("en/Properties", "/en/properties")]
    [InlineData("en/properties/12/", "/en/properties/12")]
    public async Task The_address_is_canonical_or_redirected(string path, string target)
    {
        var page = await Get(path);

        page.Status.ShouldBe(301);
        page.Location.ShouldBe(target);
    }

    [Fact]
    public async Task A_page_the_module_does_not_have_is_a_404_and_a_failing_module_a_503()
    {
        (await Get("ar/properties/99")).Status.ShouldBe(404);
        _module.Failing = true;
        (await Get("ar/properties")).Status.ShouldBe(503);
    }

    [Fact]
    public async Task Switched_off_the_addresses_are_ordinary_ones()
    {
        (await Get("ar/properties", enabled: false)).Status.ShouldBe(404);
        _module.Asked.ShouldBeEmpty();
    }

    [Fact]
    public void A_plain_get_form_to_the_site_is_let_through_and_no_other_form()
    {
        ModulePage.IsSafeHtml("<form method=\"get\" action=\"/ar/properties\"><input name=\"city\"><button>go</button></form>").ShouldBeTrue();
        ModulePage.IsSafeHtml("<form method=\"post\" action=\"/ar/properties\"></form>").ShouldBeFalse();
        ModulePage.IsSafeHtml("<form method=\"get\" action=\"https://evil.example/\"></form>").ShouldBeFalse();
        ModulePage.IsSafeHtml("<form method=\"get\" action=\"//evil.example/\"></form>").ShouldBeFalse();
    }

    [Theory]
    [InlineData("""{"title":"t","html":"<script>x</script>"}""")]
    [InlineData("""{"title":"t","html":"<p>x</p>","next":"https://evil.example/"}""")]
    [InlineData("""{"title":"t","html":"<p>x</p>","next":"//evil.example/"}""")]
    [InlineData("""{"title":"t","html":"<p>x</p>","breadcrumbs":[{"name":"a","path":"javascript:alert(1)"}]}""")]
    [InlineData("""{"title":"","html":"<p>x</p>"}""")]
    [InlineData("[]")]
    public void A_page_that_could_run_script_or_leave_the_site_is_refused(string json) =>
        Should.Throw<JsonException>(() => ModulePage.Parse(json));
}
