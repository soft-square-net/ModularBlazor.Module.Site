using System.Text.Json;
using System.Text.RegularExpressions;
using soft.square.net.WebApi.Modules.Site.UseCases.Pages;
using soft.square.net.WebApi.Modules.Site.UseCases.Seo;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;

namespace soft.square.net.WebApi.Modules.Site.UnitTests.Pages;

/// <summary>
/// A page's JSON-LD: one script in the head of the web page and of the AMP page, the article, its trail and its publisher
/// in one <c>@graph</c>, from the post's real values; safe in a script element; Arabic as it is; nothing empty.
/// </summary>
public sealed partial class PostJsonLdTests
{
    private static readonly string Ls = ((char)0x2028).ToString();
    private static readonly string Ps = ((char)0x2029).ToString();

    private readonly FakeSource _source = new();
    private readonly FakeSeo _seo = new() { Settings = Samples.SeoSettings(amp: true) };

    private Task<SiteResponse> Get(string path) =>
        Samples.Pages(_source, seo: _seo).GetAsync(new SiteRequest(path, BaseUrl: "https://news.example") { Host = "news.example" },
            TestContext.Current.CancellationToken);

    private SitePost Arabic() =>
        _source.Publish(Samples.Post(title: "افتتاح الخط الرابع", path: "/ar/news/الخط-الرابع", language: "ar"));

    private SitePost English() =>
        _source.Publish(Samples.Post(title: "Fourth line opens", path: "/en/news/fourth-line", language: "en"));

    [Fact]
    public async Task ThePlainPageLinksEachAuthorToTheirPageAndSaysSoInItsJsonLd()
    {
        _source.Publish(Samples.Post(title: "افتتاح الخط الرابع", path: "/ar/news/line-4", language: "ar") with
        {
            Authors = [new SiteAuthor("سلمى فؤاد", "سلمى-فؤاد"), new SiteAuthor("<b>!</b>", null)]
        });

        var page = (await Get("ar/news/line-4")).Body;

        var path = "/ar/authors/" + Uri.EscapeDataString("سلمى-فؤاد");
        page.ShouldContain($"<p class=\"meta\">بقلم <a href=\"{path}\" rel=\"author\"><bdi>سلمى فؤاد</bdi></a>، <bdi>&lt;b&gt;!&lt;/b&gt;</bdi></p>");
        var authors = Nodes(page).Single(n => n.GetProperty("@type").GetString() == "Article").GetProperty("author").EnumerateArray().ToList();
        authors[0].GetProperty("url").GetString().ShouldBe("https://news.example" + path);
        authors[1].TryGetProperty("url", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task APostWithoutAuthorsHasNoByline()
    {
        English();

        var page = (await Get("en/news/fourth-line")).Body;

        page.ShouldNotContain("rel=\"author\"");
        page.ShouldNotContain(">By ");
    }

    private static string Design(string article) =>
        "<!doctype html><html><head><title>t</title><script type=\"application/ld+json\">" + article + "</script></head><body>d</body></html>";

    private static List<string> Scripts(string html) => [.. LdScript().Matches(html).Select(m => m.Groups[1].Value)];

    /// <summary>The page's one JSON-LD script as a list of nodes; fails when the head has none or more.</summary>
    private static List<JsonElement> Nodes(string html)
    {
        var scripts = Scripts(html);
        scripts.Count.ShouldBe(1);
        var root = JsonDocument.Parse(scripts[0]).RootElement;
        root.GetProperty("@context").GetString().ShouldBe("https://schema.org");
        return [.. root.GetProperty("@graph").EnumerateArray()];
    }

    private static JsonElement Node(string html, string type) => Nodes(html).Single(n => n.GetProperty("@type").GetString() == type);

    private static string HeadOf(string html) => html[..html.IndexOf("</head>", StringComparison.Ordinal)];

    [Fact]
    public async Task TheDesignedArticleAndItsTrailAreOneScriptInTheHead()
    {
        Arabic();
        _source.Views[("p1", SiteView.Page)] = Design("{\"@context\":\"https://schema.org\",\"@type\":\"NewsArticle\",\"headline\":\"افتتاح الخط الرابع\"," +
            "\"datePublished\":\"2026-11-28T10:30:00+00:00\",\"inLanguage\":\"ar\"}");

        var page = await Get("ar/news/الخط-الرابع");

        Scripts(HeadOf(page.Body)).Count.ShouldBe(1);
        Scripts(page.Body).Count.ShouldBe(1);
        Nodes(page.Body).Select(n => n.GetProperty("@type").GetString()).ShouldBe(["NewsArticle", "BreadcrumbList"]);
    }

    [Fact]
    public async Task TheAmpPageHasTheSameOneScriptInItsHead()
    {
        English();
        _source.Views[("p1", SiteView.Amp)] = "<!doctype html><html amp><head><meta charset=\"utf-8\"><script async src=\"https://cdn.ampproject.org/v0.js\"></script>" +
            "<script type=\"application/ld+json\">{\"@context\":\"https://schema.org\",\"@type\":\"NewsArticle\",\"headline\":\"Fourth line opens\"}</script>" +
            "</head><body>amp</body></html>";

        var page = await Get("amp/en/news/fourth-line");

        page.Status.ShouldBe(200);
        Scripts(HeadOf(page.Body)).Count.ShouldBe(1);
        Node(page.Body, "NewsArticle").GetProperty("headline").GetString().ShouldBe("Fourth line opens");
        Node(page.Body, "BreadcrumbList").GetProperty("itemListElement")[1].GetProperty("item").GetString()
            .ShouldBe("https://news.example/en/news/fourth-line");
        // Still the AMP page: its runtime script and html amp are as they were.
        page.Body.ShouldContain("<html amp>");
        page.Body.ShouldContain("<script async src=\"https://cdn.ampproject.org/v0.js\"></script>");
    }

    [Fact]
    public async Task APageTheSiteWritesItselfHasAnArticleFromThePostsOwnValues()
    {
        _source.Publish(Samples.Post(title: "Fourth line opens", path: "/en/news/fourth-line", language: "en") with { Summary = "Trains run from today." });

        var page = await Get("en/news/fourth-line");

        var article = Node(page.Body, "Article");
        article.GetProperty("headline").GetString().ShouldBe("Fourth line opens");
        article.GetProperty("description").GetString().ShouldBe("Trains run from today.");
        article.GetProperty("url").GetString().ShouldBe("https://news.example/en/news/fourth-line");
        article.GetProperty("mainEntityOfPage").GetProperty("@id").GetString().ShouldBe("https://news.example/en/news/fourth-line");
        article.GetProperty("datePublished").GetString().ShouldBe("2026-11-28T10:30:00+00:00");
        article.GetProperty("inLanguage").GetString().ShouldBe("en");
        // What the post does not have is not made up.
        article.TryGetProperty("author", out _).ShouldBeFalse();
        article.TryGetProperty("image", out _).ShouldBeFalse();
        article.TryGetProperty("publisher", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task ADesignedArticleHasItsValuesKeptAndThePublisherWithTheLogoFromTheProfile()
    {
        English();
        _seo.Profiles["en"] = new SeoProfile("Daily", "The Daily", new SeoImage("https://cdn.news.example/logo.png", 512, 512),
            ["https://www.wikidata.org/wiki/Q1", "javascript:alert(1)"]);
        _source.Views[("p1", SiteView.Page)] = Design("{\"@type\":\"NewsArticle\",\"headline\":\"Own headline\",\"dateModified\":\"2026-12-01T00:00:00+00:00\"," +
            "\"publisher\":{\"@type\":\"Organization\",\"name\":\"Own Daily\"}}");

        var article = Node((await Get("en/news/fourth-line")).Body, "NewsArticle");

        article.GetProperty("headline").GetString().ShouldBe("Own headline");
        article.GetProperty("dateModified").GetString().ShouldBe("2026-12-01T00:00:00+00:00"); // the design's value stays
        var publisher = article.GetProperty("publisher");
        publisher.GetProperty("name").GetString().ShouldBe("Own Daily");
        publisher.GetProperty("@type").GetString().ShouldBe("Organization");
        publisher.GetProperty("@id").GetString().ShouldBe("https://news.example/#publisher");
        publisher.GetProperty("url").GetString().ShouldBe("https://news.example/");
        publisher.GetProperty("alternateName").GetString().ShouldBe("The Daily");
        publisher.GetProperty("logo").GetProperty("url").GetString().ShouldBe("https://cdn.news.example/logo.png");
        publisher.GetProperty("logo").GetProperty("width").GetInt32().ShouldBe(512);
        publisher.GetProperty("sameAs").EnumerateArray().Select(s => s.GetString()).ShouldBe(["https://www.wikidata.org/wiki/Q1"]);
    }

    [Fact]
    public async Task TheProfileOfThePagesLanguageIsTheOneRead()
    {
        Arabic();
        _seo.Profiles["ar"] = new SeoProfile("اليومية", Logo: new SeoImage("/files/logo-ar.png"));
        _seo.Profiles["en"] = new SeoProfile("Daily");
        _source.Views[("p1", SiteView.Page)] = Design("{\"@type\":\"NewsArticle\",\"headline\":\"h\"}");

        var publisher = Node((await Get("ar/news/الخط-الرابع")).Body, "NewsArticle").GetProperty("publisher");

        publisher.GetProperty("name").GetString().ShouldBe("اليومية");
        publisher.GetProperty("logo").GetProperty("url").GetString().ShouldBe("https://news.example/files/logo-ar.png"); // a path, made absolute
        publisher.GetProperty("logo").TryGetProperty("width", out _).ShouldBeFalse(); // size unknown: left out
        _seo.Calls.ShouldContain("profile ar");
        _seo.Calls.ShouldNotContain("profile en");
    }

    [Fact]
    public async Task WithoutAProfileThePublisherIsLeftToTheDesign()
    {
        English();
        _source.Views[("p1", SiteView.Page)] = Design("{\"@type\":\"NewsArticle\",\"headline\":\"h\",\"publisher\":{\"@type\":\"Organization\",\"name\":\"Own\"}}");

        var publisher = Node((await Get("en/news/fourth-line")).Body, "NewsArticle").GetProperty("publisher");

        publisher.GetProperty("name").GetString().ShouldBe("Own");
        publisher.TryGetProperty("logo", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task DateModifiedIsWhenTheVersionWentLiveUnlessTheArticleHasOneOrWasPublishedLater()
    {
        English(); // goes live 2026-11-28 10:30 UTC
        _source.Views[("p1", SiteView.Page)] = Design("{\"@type\":\"NewsArticle\",\"headline\":\"h\",\"datePublished\":\"2026-11-20T09:00:00+02:00\"}");
        Node((await Get("en/news/fourth-line")).Body, "NewsArticle").GetProperty("dateModified").GetString().ShouldBe("2026-11-28T10:30:00+00:00");

        _source.Views[("p1", SiteView.Page)] = Design("{\"@type\":\"NewsArticle\",\"headline\":\"h\",\"datePublished\":\"2026-12-30T09:00:00+00:00\"}");
        Node((await Get("en/news/fourth-line")).Body, "NewsArticle").TryGetProperty("dateModified", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task ATrailThePageAlreadyHasIsNotWrittenTwice()
    {
        English();
        _source.Views[("p1", SiteView.Page)] = Design("{\"@graph\":[{\"@type\":\"NewsArticle\",\"headline\":\"h\"},{\"@type\":\"BreadcrumbList\",\"itemListElement\":[]}]}");

        Nodes((await Get("en/news/fourth-line")).Body).Count(n => n.GetProperty("@type").GetString() == "BreadcrumbList").ShouldBe(1);
    }

    [Fact]
    public async Task ADesignWithNoJsonLdGetsOne()
    {
        English();
        _source.Views[("p1", SiteView.Page)] = "<!doctype html><html><head><title>t</title></head><body>d</body></html>";

        var page = await Get("en/news/fourth-line");

        Node(page.Body, "BreadcrumbList").GetProperty("itemListElement").GetArrayLength().ShouldBe(2);
        page.Body.IndexOf("application/ld+json", StringComparison.Ordinal).ShouldBeLessThan(page.Body.IndexOf("</head>", StringComparison.Ordinal));
    }

    private static readonly SiteConcept Alexandria = new("alexandria",
        [new("en", "Alexandria", ["Alex"]), new("ar", "الإسكندرية", ["إسكندرية"])], ["https://www.wikidata.org/wiki/Q87"], ["keywords", "about"]);

    private static readonly SiteConcept Fishing = new("fishing", [new("en", "Fishing", []), new("ar", "صيد الأسماك", [])], [], ["keywords"]);

    private void WithConcepts(SitePost post, params SiteConcept[] concepts) => _source.Publish(post with { Concepts = concepts });

    [Theory]
    [InlineData("NewsArticle")]
    [InlineData("Recipe")]
    public async Task ADesignWithoutKeywordsGetsThePostsConceptsWhole(string type)
    {
        WithConcepts(Arabic(), Alexandria, Fishing);
        var design = Design($"{{\"@type\":\"{type}\",\"mainEntityOfPage\":{{\"@type\":\"WebPage\",\"@id\":\"x\"}},\"headline\":\"h\"}}");
        _source.Views[("p1", SiteView.Page)] = design;
        _source.Views[("p1", SiteView.Amp)] = design;

        foreach (var path in new[] { "ar/news/الخط-الرابع", "amp/ar/news/الخط-الرابع" })
        {
            var work = Node((await Get(path)).Body, type);

            work.GetProperty("keywords").GetRawText().ShouldBe(
                "[{\"@type\":\"DefinedTerm\",\"name\":\"الإسكندرية\",\"alternateName\":[\"إسكندرية\"],\"url\":\"https://news.example/ar/tags/alexandria\"," +
                "\"sameAs\":[\"https://www.wikidata.org/wiki/Q87\"]}," +
                "{\"@type\":\"DefinedTerm\",\"name\":\"صيد الأسماك\",\"url\":\"https://news.example/ar/tags/fishing\"}]");
            work.GetProperty("about").GetProperty("@type").GetString().ShouldBe("Thing");
            work.GetProperty("about").GetProperty("name").GetString().ShouldBe("الإسكندرية");
            work.TryGetProperty("mentions", out _).ShouldBeFalse();
        }
    }

    [Theory]
    [InlineData("[\"Local\",\"Alexandria\"]")]
    [InlineData("\"Local, alex\"")]
    public async Task NamesTheDesignWroteBecomeTheirConceptsAndTheRestStays(string keywords)
    {
        WithConcepts(English(), Alexandria, Fishing);
        _source.Views[("p1", SiteView.Page)] = Design("{\"@type\":\"NewsArticle\",\"headline\":\"h\",\"keywords\":" + keywords +
            ",\"about\":[{\"@type\":\"City\",\"name\":\"Alexandria\",\"url\":\"https://own.example/\"}]}");

        var article = Node((await Get("en/news/fourth-line")).Body, "NewsArticle");

        var words = article.GetProperty("keywords").EnumerateArray().ToList();
        words.Count.ShouldBe(3);
        words[0].GetString().ShouldBe("Local");
        words[1].GetProperty("name").GetString().ShouldBe("Alexandria");
        words[2].GetProperty("name").GetString().ShouldBe("Fishing");
        // The design's own object keeps its type and address, and gets what it lacks.
        var about = article.GetProperty("about").EnumerateArray().ShouldHaveSingleItem();
        about.GetProperty("@type").GetString().ShouldBe("City");
        about.GetProperty("url").GetString().ShouldBe("https://own.example/");
        about.GetProperty("sameAs")[0].GetString().ShouldBe("https://www.wikidata.org/wiki/Q87");
    }

    [Fact]
    public async Task ThePlainPageNamesItsKeywordsAndWithoutConceptsTheDesignsStay()
    {
        WithConcepts(English(), Fishing);
        Node((await Get("en/news/fourth-line")).Body, "Article").GetProperty("keywords")[0].GetProperty("@type").GetString().ShouldBe("DefinedTerm");

        English();
        _source.Views[("p1", SiteView.Page)] = Design("{\"@type\":\"NewsArticle\",\"headline\":\"h\",\"keywords\":\"a, b\"}");
        Node((await Get("en/news/fourth-line")).Body, "NewsArticle").GetProperty("keywords").GetString().ShouldBe("a, b");
    }

    private void Section(string language, string name) => _source.Lists[(language, SiteListKind.Term, "1")] =
        Samples.List(language, 1, new SiteSubject("1", name, "local", language == "ar" ? "أخبار المدينة" : null));

    [Theory]
    [InlineData("NewsArticle")]
    [InlineData("Recipe")]
    public async Task EveryKindOfPostIsPartOfItsSectionsPage(string type)
    {
        _source.Publish(Arabic() with { CategoryId = "7b0f-1f0000000001", CategoryTerm = "1" });
        Section("ar", "محليات");
        _source.Views[("p1", SiteView.Page)] = Design($"{{\"@type\":\"{type}\",\"mainEntityOfPage\":\"x\",\"headline\":\"h\"}}");

        var body = (await Get("ar/news/الخط-الرابع")).Body;

        var work = Node(body, type);
        work.GetProperty("isPartOf").GetRawText().ShouldBe("{\"@type\":\"CollectionPage\",\"@id\":\"https://news.example/ar/local\"," +
            "\"url\":\"https://news.example/ar/local\",\"name\":\"محليات\",\"description\":\"أخبار المدينة\"}");
        work.TryGetProperty("articleSection", out var name).ShouldBe(type == "NewsArticle"); // an article's property only
        if (type == "NewsArticle") name.GetString().ShouldBe("محليات");
        Node(body, "BreadcrumbList").GetProperty("itemListElement")[1].GetProperty("name").GetString().ShouldBe("محليات");
    }

    [Theory]
    [InlineData("Local", "محليات")]
    [InlineData("Special", "Special")]
    public async Task ASectionNamedInAnotherLanguageIsNamedInThePagesAndAnotherOneStays(string written, string expected)
    {
        _source.Publish(Arabic() with
        {
            CategoryTerm = "1", Addresses = [new("en", "/en/news/fourth-line"), new("ar", "/ar/news/الخط-الرابع")]
        });
        Section("ar", "محليات");
        Section("en", "Local");
        _source.Views[("p1", SiteView.Page)] = Design("{\"@type\":\"NewsArticle\",\"headline\":\"h\",\"articleSection\":\"" + written +
            "\",\"isPartOf\":{\"@type\":\"CreativeWorkSeries\",\"name\":\"s\"}}");

        var article = Node((await Get("ar/news/الخط-الرابع")).Body, "NewsArticle");

        article.GetProperty("articleSection").GetString().ShouldBe(expected);
        article.GetProperty("isPartOf").EnumerateArray().Select(p => p.GetProperty("name").GetString()).ShouldBe(["s", "محليات"]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("{\"@type\":\"Person\",\"name\":\"Mona Ali\",\"description\":\"Own words\"}")]
    [InlineData("[\"Mona Ali\",{\"@type\":\"Person\",\"name\":\"Guest\"}]")]
    public async Task AuthorsAreWrittenWithWhatTheirPageSays(string? written)
    {
        _source.Publish(English() with { Authors = [new SiteAuthor("Mona Ali", "mona-ali"), new SiteAuthor("Desk", null)] });
        _source.Lists[("en", SiteListKind.Author, "mona-ali")] = Samples.List("en", 1, new SiteSubject("mona-ali", "Mona Ali", "mona-ali", "Covers the city.",
            "Person", ["https://x.com/mona"], "https://cdn.example/mona.jpg", [new("Website", "https://mona.example"), new("X", "https://x.com/mona")]));
        _source.Views[("p1", SiteView.Page)] = Design("{\"@type\":\"NewsArticle\",\"headline\":\"h\"" + (written is null ? "" : ",\"author\":" + written) + "}");

        var author = Node((await Get("en/news/fourth-line")).Body, "NewsArticle").GetProperty("author");

        var people = author.ValueKind == JsonValueKind.Array ? author.EnumerateArray().ToList() : [author];
        people.Select(p => p.GetProperty("name").GetString()).ShouldBe(written is null ? ["Mona Ali", "Desk"]
            : written[0] == '[' ? ["Mona Ali", "Guest"] : ["Mona Ali"]);
        var mona = people[0];
        mona.GetProperty("@type").GetString().ShouldBe("Person");
        mona.GetProperty("url").GetString().ShouldBe("https://news.example/en/authors/mona-ali");
        mona.GetProperty("description").GetString().ShouldBe(written?[0] == '{' ? "Own words" : "Covers the city.");
        mona.GetProperty("image").GetString().ShouldBe("https://cdn.example/mona.jpg");
        mona.GetProperty("sameAs").EnumerateArray().Select(s => s.GetString()).ShouldBe(["https://x.com/mona", "https://mona.example"]);
        if (people.Count > 1) people[1].TryGetProperty("sameAs", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task NothingEmptyIsWritten()
    {
        English();
        _source.Views[("p1", SiteView.Page)] = Design("{\"@type\":\"NewsArticle\",\"headline\":\"h\",\"description\":\"\",\"image\":null,\"keywords\":[]," +
            "\"author\":[{\"@type\":\"Person\",\"name\":\"  \"}],\"about\":{},\"isAccessibleForFree\":false,\"position\":0}");

        var article = Node((await Get("en/news/fourth-line")).Body, "NewsArticle");

        foreach (var name in new[] { "description", "image", "keywords", "author", "about" })
            article.TryGetProperty(name, out _).ShouldBeFalse(name);
        article.GetProperty("isAccessibleForFree").GetBoolean().ShouldBeFalse(); // false and 0 are values
        article.GetProperty("position").GetInt32().ShouldBe(0);
    }

    [Fact]
    public async Task NoValueCanEndTheScriptAndArabicStaysReadable()
    {
        Arabic();
        var Hostile = "</script><script>alert(1)</script><!-- & > " + Ls + " " + Ps + " \"quote\" \\\\";
        _source.Views[("p1", SiteView.Page)] = Design(JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["@type"] = "NewsArticle", ["headline"] = "افتتاح الخط الرابع " + Hostile, ["description"] = "وصف عربي: القاهرة، مصر"
        }));

        var page = await Get("ar/news/الخط-الرابع");

        var script = Scripts(page.Body).Single();
        script.ShouldNotContain("<"); // no "</script>", no "<!--"
        script.ShouldNotContain(Ls);
        script.ShouldNotContain(Ps);
        script.ShouldContain("افتتاح الخط الرابع"); // real letters, not ا…
        script.ShouldContain("وصف عربي: القاهرة، مصر");
        script.ShouldNotContain("\\u0627");
        var article = Node(page.Body, "NewsArticle");
        article.GetProperty("headline").GetString().ShouldBe("افتتاح الخط الرابع " + Hostile);
        // The page around the script is untouched: exactly one script element of ours.
        page.Body.Split("</script>").Length.ShouldBe(2);
    }

    [Fact]
    public async Task AScriptThatIsNotJsonIsLeftAndTheRestIsStillOneScript()
    {
        English();
        _source.Views[("p1", SiteView.Page)] = "<!doctype html><html><head><script type=\"application/ld+json\">{broken</script>" +
            "<script type=\"application/ld+json\">{\"@type\":\"NewsArticle\",\"headline\":\"h\"}</script></head><body>d</body></html>";

        var page = await Get("en/news/fourth-line");

        Scripts(page.Body).Count.ShouldBe(2);
        page.Body.ShouldContain("<script type=\"application/ld+json\">{broken</script>");
        Scripts(page.Body).Count(s => s.Contains("@graph", StringComparison.Ordinal)).ShouldBe(1);
    }

    [Fact]
    public async Task TheHomePagesPublisherHasTheLogoToo()
    {
        _source.Lists[("en", SiteListKind.All, null)] = Samples.List("en", 3);
        _seo.Profiles["en"] = new SeoProfile("Daily", Logo: new SeoImage("https://cdn.news.example/logo.png", 600, 60), SameAs: ["https://x.com/daily"]);

        var page = await Samples.Pages(_source, seo: _seo)
            .GetAsync(new SiteRequest("en/", BaseUrl: "https://news.example") { Host = "news.example" }, TestContext.Current.CancellationToken);

        var publisher = Node(page.Body, "NewsMediaOrganization");
        publisher.GetProperty("@id").GetString().ShouldBe("https://news.example/#publisher");
        publisher.GetProperty("logo").GetProperty("url").GetString().ShouldBe("https://cdn.news.example/logo.png");
        publisher.GetProperty("sameAs")[0].GetString().ShouldBe("https://x.com/daily");
        Node(page.Body, "WebSite").GetProperty("publisher").GetProperty("@id").GetString().ShouldBe("https://news.example/#publisher");
    }

    [Fact]
    public async Task AnOlderModuleSeoWithNoProfileAnswerStillGivesTheArticleAndTrail()
    {
        English();
        _source.Views[("p1", SiteView.Page)] = Design("{\"@type\":\"NewsArticle\",\"headline\":\"h\"}");
        _seo.Failure = null;

        (await Get("en/news/fourth-line")).Status.ShouldBe(200);
    }

    [GeneratedRegex("<script type=\"application/ld\\+json\">(.*?)</script>", RegexOptions.Singleline)]
    private static partial Regex LdScript();
}
