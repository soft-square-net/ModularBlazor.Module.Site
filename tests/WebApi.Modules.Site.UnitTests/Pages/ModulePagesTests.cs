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
        public List<string> Posted { get; } = [];
        public string PostAnswer { get; set; } = ThanksJson;

        public Task<ModulePage?> PostAsync(ModulePagesOptions options, string language, string folder, string path, IReadOnlyDictionary<string, string> fields, CancellationToken ct)
        {
            Posted.Add($"{language}|{folder}|{path}|" + string.Join(",", fields.OrderBy(f => f.Key).Select(f => $"{f.Key}={f.Value}")));
            if (Failing) throw new SiteSourceException("The module answered 500.");
            return Task.FromResult<ModulePage?>(path == "12/inquire" ? ModulePage.Parse(PostAnswer, folder) : null);
        }

        public Task<ModulePage?> GetAsync(ModulePagesOptions options, string language, string folder, string path, string query, int page, CancellationToken ct)
        {
            Asked.Add($"{language}|{folder}|{path}|{query}|{page}");
            if (Failing) throw new SiteSourceException("The module answered 500.");
            if (path is not ("" or "12")) return Task.FromResult<ModulePage?>(null);
            return Task.FromResult<ModulePage?>(ModulePage.Parse(path == "" ? ListJson : DetailJson));
        }
    }

    private const string ThanksJson = """
        { "title": "تم الإرسال", "html": "<p>شكراً</p>" }
        """;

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

    private Task<SiteResponse> Post(string path, bool accept = true, params (string, string)[] fields) =>
        Samples.Pages(_source, modulePages: _module, options: new SiteOptions
        {
            CacheSeconds = 0,
            ModulePages = { ["realestate"] = new ModulePagesOptions { Enabled = true, AcceptForms = accept, Prefix = "properties", Api = "api/realestate/public/pages",
                Titles = { ["ar"] = "العقارات" } } },
        }).PostAsync(new SiteRequest(path, BaseUrl: "https://news.example") { Host = "news.example" },
            fields.ToDictionary(f => f.Item1, f => f.Item2), TestContext.Current.CancellationToken);

    [Fact]
    public async Task A_post_to_a_module_that_accepts_forms_shows_the_modules_page_never_cached_and_not_indexed()
    {
        var page = await Post("ar/properties/12/inquire", true, ("name", "منى"), ("consent", "on"));

        page.Status.ShouldBe(200);
        page.Body.ShouldContain("شكراً");
        page.Body.ShouldContain("dir=\"rtl\"");
        page.Caching.ShouldBe(SiteCaching.Never);
        page.NoIndex.ShouldBeTrue();
        _module.Posted.ShouldBe(["ar|/ar/properties|12/inquire|consent=on,name=منى"]);
    }

    [Fact]
    public async Task The_modules_refusal_status_is_the_pages_status_and_other_statuses_are_not_let_through()
    {
        _module.PostAnswer = """{ "title": "t", "html": "<p>x</p>", "status": 429 }""";
        (await Post("ar/properties/12/inquire")).Status.ShouldBe(429);
        _module.PostAnswer = """{ "title": "t", "html": "<p>x</p>", "status": 302 }""";
        (await Post("ar/properties/12/inquire")).Status.ShouldBe(200);
    }

    [Theory]
    [InlineData("ar/properties/12/inquire", false)] // the module does not accept forms
    [InlineData("ar/properties/99/inquire", true)] // an address the module does not have
    [InlineData("ar/properties", true)] // the folder itself takes no post
    [InlineData("AR/properties/12/inquire", true)] // not the canonical address
    [InlineData("ar/other/12/inquire", true)] // not a module's folder
    public async Task A_post_that_has_no_page_is_a_404(string path, bool accept) => (await Post(path, accept)).Status.ShouldBe(404);

    [Fact]
    public async Task A_module_that_fails_a_post_is_a_503_and_never_cached()
    {
        _module.Failing = true;
        var page = await Post("ar/properties/12/inquire");

        page.Status.ShouldBe(503);
        page.Caching.ShouldBe(SiteCaching.Never);
    }

    [Fact]
    public void A_post_form_is_let_through_only_inside_the_modules_folder_and_only_when_a_folder_is_given()
    {
        const string form = "<form method=\"post\" action=\"/ar/properties/12/inquire\"><input name=\"name\"><button>go</button></form>";
        ModulePage.IsSafeHtml(form, "/ar/properties").ShouldBeTrue();
        ModulePage.IsSafeHtml(form).ShouldBeFalse(); // AcceptForms off: no folder given
        ModulePage.IsSafeHtml(form, "/ar/other").ShouldBeFalse();
        ModulePage.IsSafeHtml("<form method=\"post\" action=\"/ar/news/x\"></form>", "/ar/properties").ShouldBeFalse();
        ModulePage.IsSafeHtml("<form method=\"post\" action=\"https://evil.example/\"></form>", "/ar/properties").ShouldBeFalse();
        ModulePage.IsSafeHtml("<form method=\"post\" action=\"/ar/properties/x\"><button formaction=\"/ar/news\">go</button></form>", "/ar/properties").ShouldBeFalse();
    }

    [Fact]
    public void The_real_estate_modules_detail_page_with_its_enquiry_form_passes_the_check()
    {
        // As Module.RealEstate writes it with its LeadForm setting on: a post form inside its folder, a hidden honeypot, the consent box.
        const string detail = "<article class=\"re-detail\"><p class=\"re-price\"><strong>٢٬٥٠٠٬٠٠٠ جنيه</strong> <span class=\"meta\">للبيع</span></p><dl class=\"re-facts\"><dt>النوع</dt><dd>Residential &#183; Apartment</dd><dt>غرف النوم</dt><dd>٣</dd><dt>الحمامات</dt><dd>٢</dd><dt>المساحة</dt><dd>١٨٠ م&#178;</dd><dt>المدينة</dt><dd>القاهرة</dd></dl><p class=\"re-map\"><a href=\"https://www.openstreetmap.org/?mlat=30.0131&amp;mlon=31.4381#map=17/30.0131/31.4381\" rel=\"noopener noreferrer nofollow\">عرض على الخريطة (OpenStreetMap)</a></p><form method=\"post\" action=\"/ar/properties/5/inquire\" class=\"re-lead\" id=\"inquire\"><h2>استفسر عن هذا العقار</h2><input type=\"hidden\" name=\"listing\" value=\"8d4899ec-0b45-4dc7-b45e-cc8c6cfcc356\"><label>الاسم <input name=\"name\" maxlength=\"120\" required value=\"\"></label><label>الهاتف <input name=\"phone\" type=\"tel\" maxlength=\"40\" value=\"\"></label><label>البريد الإلكتروني <input name=\"email\" type=\"email\" maxlength=\"200\" value=\"\"></label><label>الرسالة <textarea name=\"message\" rows=\"4\" maxlength=\"2000\"></textarea></label><div hidden aria-hidden=\"true\"><label>Website <input name=\"website\" tabindex=\"-1\" autocomplete=\"off\"></label></div><label class=\"re-consent\"><input type=\"checkbox\" name=\"consent\" value=\"on\" required> أوافق على أن تحتفظ الوكالة بالاسم ووسيلة التواصل والرسالة التي أرسلتها، وأن تستخدمها فقط للرد على استفساري عن هذا العقار. تُحفظ البيانات 12 شهراً ثم تُحذف، ويحق لي طلب الاطلاع عليها أو حذفها في أي وقت.</label><p class=\"re-privacy\"><a href=\"/privacy\" rel=\"noopener noreferrer\">سياسة الخصوصية</a></p><button type=\"submit\">إرسال</button></form><p><a href=\"/ar/properties\">العودة إلى البحث</a></p></article>";
        ModulePage.IsSafeHtml(detail, "/ar/properties").ShouldBeTrue();
        ModulePage.IsSafeHtml(detail).ShouldBeFalse(); // the same page while AcceptForms is off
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
        // A class and an id on the form (as Module.RealEstate writes its search form), but no other attribute.
        ModulePage.IsSafeHtml("<form method=\"get\" action=\"/ar/properties\" class=\"re-search\" id=\"s\"></form>").ShouldBeTrue();
        ModulePage.IsSafeHtml("<form method=\"get\" action=\"/ar/properties\" class=\"x\" onsubmit=\"y\"></form>").ShouldBeFalse();
        ModulePage.IsSafeHtml("<form method=\"get\" action=\"/ar/properties\" class=\"x&quot;\"></form>").ShouldBeFalse();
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
