using System.Text.Json;
using System.Text.RegularExpressions;
using soft.square.net.WebApi.Modules.Site.UseCases.Pages;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;

namespace soft.square.net.WebApi.Modules.Site.UnitTests.Pages;

/// <summary>Breadcrumbs on post pages (shown and as <c>BreadcrumbList</c>), and the indexable flag off.</summary>
public sealed partial class BreadcrumbAndIndexingTests
{
    private readonly FakeSource _source = new();
    private readonly FakeSeo _seo = new();
    private bool _indexable = true;

    private Task<SiteResponse> Get(string path) =>
        Samples.Pages(_source, seo: _seo, indexable: _indexable)
            .GetAsync(new SiteRequest(path, BaseUrl: "https://news.example") { Host = "news.example" }, TestContext.Current.CancellationToken);

    private SitePost Arabic(string? category = "daily-12") =>
        _source.Publish(Samples.Post(title: "افتتاح الخط الرابع", path: "/ar/news/الخط-الرابع", language: "ar") with { CategoryId = category });

    [Fact]
    public async Task APostsTrailIsHomeSectionPost()
    {
        Arabic();
        _source.Lists[("ar", SiteListKind.Term, "12")] = Samples.List("ar", 1, new SiteSubject("12", "سياسة", "politics"));

        var page = await Get("ar/news/الخط-الرابع");

        page.Body.ShouldContain("<nav class=\"site-crumbs\" aria-label=\"مسار التنقل\"");
        page.Body.ShouldContain("<li><a href=\"/ar/\">الرئيسية</a>");
        page.Body.ShouldContain("<li><a href=\"/ar/politics\">سياسة</a>");
        page.Body.ShouldContain("<li aria-current=\"page\">افتتاح الخط الرابع</li>");
        _source.Calls.ShouldContain("lists ar Term 12 1 1");

        var crumbs = Node(page.Body, "BreadcrumbList").GetProperty("itemListElement");
        crumbs.GetArrayLength().ShouldBe(3);
        crumbs[0].GetProperty("item").GetString().ShouldBe("https://news.example/ar/");
        crumbs[1].GetProperty("item").GetString().ShouldBe("https://news.example/ar/politics");
        crumbs[2].GetProperty("item").GetString().ShouldBe("https://news.example" + SiteAddress.Encode("/ar/news/الخط-الرابع"));
        crumbs[2].GetProperty("position").GetInt32().ShouldBe(3);
    }

    [Fact]
    public async Task ADesignedPageGetsTheTrailAfterItsBodyAndTheJsonLdInItsHead()
    {
        Arabic(category: null);
        _source.Views[("p1", SiteView.Page)] = "<!doctype html><html lang=\"ar\"><head><title>t</title></head><body class=\"x\"><main>d</main></body></html>";

        var page = await Get("ar/news/الخط-الرابع");

        page.Body.ShouldStartWith("<!doctype html><html lang=\"ar\"><head><title>t</title><script type=\"application/ld+json\">");
        page.Body.ShouldContain("</script>" + SiteFrame.Style + "</head><body class=\"x\"><header class=\"site-head\">");
        page.Body.ShouldContain("</header><nav class=\"site-crumbs\"");
        page.Body.ShouldContain("</nav><main>d</main><footer class=\"site-foot\">");
        page.Body.ShouldEndWith("</footer></body></html>");
        Node(page.Body, "BreadcrumbList").GetProperty("itemListElement").GetArrayLength().ShouldBe(2); // no section
    }

    [Fact]
    public async Task ADesignedArticleGetsItsSectionFromTheTrail()
    {
        Arabic();
        _source.Lists[("ar", SiteListKind.Term, "12")] = Samples.List("ar", 1, new SiteSubject("12", "سياسة", "politics"));
        _source.Views[("p1", SiteView.Page)] = "<!doctype html><html><head>" +
            "<script type=\"application/ld+json\">{\"@context\":\"https://schema.org\",\"@type\":\"NewsArticle\",\"headline\":\"a \u003c b\"}</script>" +
            "<script type=\"application/ld+json\">{\"@context\":\"https://schema.org\",\"@graph\":[{\"@type\":\"WebPage\"},{\"@type\":[\"Article\",\"ReportageNewsArticle\"]},{\"@type\":\"NewsArticle\",\"articleSection\":\"Own\"}]}</script>" +
            "<script type=\"application/ld+json\">not json</script>" +
            "</head><body>d</body></html>";

        var page = await Get("ar/news/الخط-الرابع");

        // One script for everything that parsed (the article, the other graph, the trail); the one that is not JSON stays.
        var scripts = LdScript().Matches(page.Body).Select(m => m.Groups[1].Value).ToList();
        scripts.Count.ShouldBe(2);
        scripts.ShouldContain("not json");
        var graph = JsonDocument.Parse(scripts.Single(s => s != "not json")).RootElement.GetProperty("@graph").EnumerateArray().ToList();
        graph.Count.ShouldBe(5);
        var article = graph[0];
        article.GetProperty("articleSection").GetString().ShouldBe("سياسة");
        article.GetProperty("headline").GetString().ShouldBe("a < b");
        graph[1].TryGetProperty("articleSection", out _).ShouldBeFalse(); // a WebPage is no article
        graph[2].GetProperty("articleSection").GetString().ShouldBe("سياسة");
        graph[3].GetProperty("articleSection").GetString().ShouldBe("Own");
        graph[4].GetProperty("@type").GetString().ShouldBe("BreadcrumbList");
        page.Body.ShouldContain("<script type=\"application/ld+json\">not json</script>");
    }

    [Fact]
    public async Task WithoutASectionAnArticleHasNoSection()
    {
        Arabic(category: null);
        const string ld = "<script type=\"application/ld+json\">{\"@type\": \"NewsArticle\"}</script>";
        _source.Views[("p1", SiteView.Page)] = "<!doctype html><html><head>" + ld + "</head><body>d</body></html>";

        var article = Node((await Get("ar/news/الخط-الرابع")).Body, "NewsArticle");

        article.TryGetProperty("articleSection", out _).ShouldBeFalse();
    }

    [Theory]
    [InlineData("press-1-12", "12")]
    [InlineData("12", "12")]
    [InlineData("politics", "politics")]
    [InlineData("  ", null)]
    [InlineData(null, null)]
    public void TheSectionIsTheCategorysTerm(string? category, string? term) => SitePages.SectionTerm(category).ShouldBe(term);

    [Fact]
    public async Task ASectionThatCannotBeReadLeavesItOutOfTheTrail()
    {
        Arabic();
        // No list for the term: Content's "no such term".

        var page = await Get("ar/news/الخط-الرابع");

        page.Status.ShouldBe(200);
        Node(page.Body, "BreadcrumbList").GetProperty("itemListElement").GetArrayLength().ShouldBe(2);
    }

    [Fact]
    public async Task NotIndexableADesignedPageIsNoindexWithTheRibbon()
    {
        _indexable = false;
        Arabic(category: null);
        _source.Views[("p1", SiteView.Page)] = "<!doctype html><html><head><title>t</title></head><body><main>d</main></body></html>";

        var page = await Get("ar/news/الخط-الرابع");

        page.NoIndex.ShouldBeTrue();
        page.Body.ShouldContain(PageInjection.NoIndexMeta + "</head>");
        // The ribbon first, then the site's header, then the trail.
        page.Body.ShouldContain("<body><div class=\"site-staging\" role=\"note\"");
        page.Body.ShouldContain("</div><header class=\"site-head\">");
        page.Body.ShouldContain("</header><nav class=\"site-crumbs\"");
    }

    [Fact]
    public async Task ModuleSeosIndexableOffCountsToo()
    {
        _seo.Settings = Samples.SeoSettings(indexable: false);
        Arabic(category: null);

        var page = await Get("ar/news/الخط-الرابع");

        page.NoIndex.ShouldBeTrue();
        page.Body.ShouldContain("site-staging");
    }

    [Fact]
    public async Task NotIndexableEveryAnswerHasTheHeader()
    {
        _indexable = false;

        (await Get("en/news/nothing")).NoIndex.ShouldBeTrue();
        (await Get("")).NoIndex.ShouldBeTrue();
    }

    [Fact]
    public async Task IndexableThereIsNoRibbon()
    {
        Arabic(category: null);

        var page = await Get("ar/news/الخط-الرابع");

        page.NoIndex.ShouldBeFalse();
        page.Body.ShouldNotContain("site-staging");
        page.Body.ShouldNotContain("noindex");
    }

    /// <summary>The one JSON-LD script of the page, and in its <c>@graph</c> the node of a type.</summary>
    private static JsonElement Node(string html, string type)
    {
        var scripts = LdScript().Matches(html).Select(m => m.Groups[1].Value).ToList();
        scripts.Count.ShouldBe(1);
        return JsonDocument.Parse(scripts[0]).RootElement.GetProperty("@graph").EnumerateArray()
            .Single(n => n.GetProperty("@type").GetString() == type);
    }

    [GeneratedRegex("<script type=\"application/ld\\+json\">(.*?)</script>", RegexOptions.Singleline)]
    private static partial Regex LdScript();
}

public sealed class SiteJsonLdTests
{
    [Fact]
    public void AScriptCannotBeEndedByAValueAndKeepsArabicReadable()
    {
        var script = SiteJsonLd.Script(SiteJsonLd.BreadcrumbList([new Crumb("</script><script>alert(1)</script> & سياسة")]));

        script.ShouldStartWith("<script type=\"application/ld+json\">");
        script.ShouldEndWith("</script>");
        script[..^"</script>".Length].ShouldNotContain("</");
        script.ShouldContain("\\u003c/script\\u003e");
        script.ShouldContain("\\u0026 سياسة");
        System.Text.Json.JsonDocument.Parse(script["<script type=\"application/ld+json\">".Length..^"</script>".Length])
            .RootElement.GetProperty("itemListElement")[0].GetProperty("name").GetString()
            .ShouldBe("</script><script>alert(1)</script> & سياسة");
    }
}
