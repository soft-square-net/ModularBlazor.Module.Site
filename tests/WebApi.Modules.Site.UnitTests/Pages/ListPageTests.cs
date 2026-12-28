using System.Text.Json;
using System.Text.RegularExpressions;
using soft.square.net.WebApi.Modules.Site.UseCases;
using soft.square.net.WebApi.Modules.Site.UseCases.Pages;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;

namespace soft.square.net.WebApi.Modules.Site.UnitTests.Pages;

/// <summary>The home, section and tag pages: Content's lists in the site's template, Module.Seo's head values.</summary>
public sealed partial class ListPageTests
{
    private readonly FakeSource _source = new();
    private readonly FakeSeo _seo = new();
    private bool _indexable = true;

    private static readonly SiteSubject Politics = new("12", "Politics", "politics", "Elections, parliament and government.");
    private static readonly SiteSubject PoliticsAr = new("12", "سياسة", "politics", "الانتخابات والبرلمان والحكومة.");
    private static readonly SiteSubject Metro = new("kw-9", "Cairo Metro", "cairo-metro", "The city's underground railway.", "Place",
        ["https://www.wikidata.org/wiki/Q1025418", "https://en.wikipedia.org/wiki/Cairo_Metro"]);
    private static readonly SiteSubject MetroAr = Metro with { Name = "مترو القاهرة", Description = "شبكة قطارات الأنفاق في القاهرة." };

    public ListPageTests()
    {
        _source.Lists[("en", SiteListKind.All, null)] = Samples.List("en", 3);
        _source.Lists[("ar", SiteListKind.All, null)] = Samples.List("ar", 3);
        _source.Lists[("en", SiteListKind.Term, "politics")] = Samples.List("en", 2, Politics);
        _source.Lists[("ar", SiteListKind.Term, "politics")] = Samples.List("ar", 2, PoliticsAr);
        _source.Lists[("en", SiteListKind.Term, "12")] = Samples.List("en", 2, Politics);
        _source.Lists[("ar", SiteListKind.Term, "12")] = Samples.List("ar", 2, PoliticsAr);
        _source.Lists[("en", SiteListKind.Concept, "kw-9")] = Samples.List("en", 2, Metro);
        _source.Lists[("ar", SiteListKind.Concept, "kw-9")] = Samples.List("ar", 2, MetroAr);
        _source.Lists[("en", SiteListKind.Concept, "cairo-metro")] = Samples.List("en", 2, Metro);
        _source.Lists[("ar", SiteListKind.Concept, "cairo-metro")] = Samples.List("ar", 2, MetroAr);
    }

    private Task<SiteResponse> Get(string path, string? page = null, string? lang = null, int pageSize = 20) =>
        Samples.Pages(_source, seo: _seo, indexable: _indexable, options: new SiteOptions { CacheSeconds = 0, ListPageSize = pageSize })
            .GetAsync(new SiteRequest(path, lang, BaseUrl: "https://news.example") { Host = "news.example", Page = page, SiteName = "Acme News" },
                TestContext.Current.CancellationToken);

    [Theory]
    [InlineData("en/", "home.en")]
    [InlineData("ar/", "home.ar")]
    [InlineData("en/politics", "section.en")]
    [InlineData("ar/politics", "section.ar")]
    [InlineData("en/tags/cairo-metro", "tag.en")]
    [InlineData("ar/tags/cairo-metro", "tag.ar")]
    public async Task ThePagesMatchTheirGoldenFiles(string path, string golden)
    {
        var page = await Get(path);

        page.Status.ShouldBe(200);
        page.ContentType.ShouldBe(SiteResponse.Html);
        page.ContentSecurityPolicy.ShouldBe(DefaultTemplate.ListCsp);
        Golden.Match(golden, page.Body);
    }

    [Fact]
    public async Task AListPageLoadsWhatDrawsItsCardsBeforeItsOwnStyle()
    {
        var page = (await Get("en/politics")).Body;

        var core = page.IndexOf("<link rel=\"stylesheet\" href=\"/_content/soft.square.net.UI.MudTail/css/mudtail.min.css\">", StringComparison.Ordinal);
        var editorial = page.IndexOf("<link rel=\"stylesheet\" href=\"/_content/soft.square.net.UI.MudTail/css/packs/editorial.min.css\">", StringComparison.Ordinal);
        core.ShouldBeGreaterThan(0);
        editorial.ShouldBeGreaterThan(core);
        page.IndexOf("<style>", StringComparison.Ordinal).ShouldBeGreaterThan(editorial); // the page's own style wins
        // The colors and measures of a display hold only inside a data-mb-page.
        Regex.Count(page, "<li data-mb-page>").ShouldBe(2);
    }

    [Theory]
    [InlineData("", 0)]
    [InlineData(" /css/a.css , /css/b.css?x=1&y=2 ,", 2)]
    public async Task TheStylesheetsAreASetting(string setting, int count)
    {
        var page = (await Samples.Pages(_source, seo: _seo, options: new SiteOptions { CacheSeconds = 0, ListStylesheets = setting })
            .GetAsync(new SiteRequest("en/politics", null, BaseUrl: "https://news.example") { Host = "news.example" },
                TestContext.Current.CancellationToken)).Body;

        Regex.Count(page, "rel=\"stylesheet\"").ShouldBe(count);
        page.Contains("href=\"/css/b.css?x=1&amp;y=2\"", StringComparison.Ordinal).ShouldBe(count == 2);
        page.ShouldNotContain("UI.MudTail/css");
    }

    private static readonly SiteSubject Mona = new("mona-ali", "Mona Ali", "mona-ali", "Writes about cities.", "Person",
        ["https://example.org/mona"], "https://api.example.com/mona.jpg", [new SiteProfileLink("Website", "https://example.org/mona")]);

    [Fact]
    public async Task AnAuthorsPageShowsWhoTheyAreAndTheirPosts()
    {
        _source.Lists[("en", SiteListKind.Author, "mona-ali")] = Samples.List("en", 2, Mona);

        var page = await Get("en/authors/mona-ali");

        page.Status.ShouldBe(200);
        page.Body.ShouldContain("<title>Mona Ali – Daily</title>");
        page.Body.ShouldContain("<link rel=\"canonical\" href=\"https://news.example/en/authors/mona-ali\">");
        page.Body.ShouldContain("<img class=\"site-photo\" src=\"https://api.example.com/mona.jpg\" alt=\"\" width=\"96\" height=\"96\"><h1>Mona Ali</h1>");
        page.Body.ShouldContain("<p class=\"site-intro\">Writes about cities.</p>");
        page.Body.ShouldContain("<a rel=\"me nofollow\" href=\"https://example.org/mona\">Website</a>");
        page.Body.ShouldContain("\"@type\":\"Person\"");
        page.Body.ShouldContain("data-df-display=\"card\"");
        page.Body.ShouldNotContain("application/rss+xml");
    }

    [Fact]
    public async Task AnAuthorWithoutPostsStillHasAPageAndAnUnknownOneHasNone()
    {
        _source.Lists[("en", SiteListKind.Author, "mona-ali")] = Samples.List("en", 0, Mona);

        (await Get("en/authors/mona-ali")).Status.ShouldBe(200);
        (await Get("en/authors/nobody")).Status.ShouldBe(404);
    }

    [Fact]
    public async Task ABylinesOwnLinkGoesToTheAuthorsAddress()
    {
        _source.Lists[("en", SiteListKind.Author, "منى-علي")] = Samples.List("en", 1, Mona);

        var page = await Get("en/authors/منى-علي");

        page.Status.ShouldBe(301);
        page.Location.ShouldBe("/en/authors/mona-ali");
    }

    [Fact]
    public async Task TheHomePageHasItsHeadItsLanguagesFeedsAndTheSitesJsonLd()
    {
        var page = await Get("en/");

        page.Body.ShouldContain("<html lang=\"en\" dir=\"ltr\">");
        page.Body.ShouldContain("<title>Daily</title><meta name=\"description\" content=\"Today&#39;s news\">");
        page.Body.ShouldContain("<link rel=\"canonical\" href=\"https://news.example/en/\">");
        page.Body.ShouldContain("<link rel=\"alternate\" hreflang=\"ar\" href=\"https://news.example/ar/\">");
        page.Body.ShouldContain("<link rel=\"alternate\" hreflang=\"x-default\" href=\"https://news.example/\">");
        page.Body.ShouldContain("<link rel=\"alternate\" type=\"application/rss+xml\" title=\"Daily – RSS\" href=\"/en/feed.xml\">");
        page.Body.ShouldContain("<link rel=\"alternate\" type=\"application/atom+xml\" title=\"Daily – Atom\" href=\"/en/atom.xml\">");
        page.Body.ShouldContain("<h1>Daily</h1>");
        page.Body.ShouldContain("data-df-display=\"card\"");
        page.Body.ShouldNotContain("class=\"site-crumbs\"");
        page.NoIndex.ShouldBeFalse();
        _source.Calls.ShouldContain("lists en All  1 20 card");

        var graph = JsonLd(page.Body).GetProperty("@graph").EnumerateArray().ToList();
        graph.Select(n => n.GetProperty("@type").GetString()).ShouldBe(["WebSite", "NewsMediaOrganization", "ItemList"]);
        graph[0].GetProperty("url").GetString().ShouldBe("https://news.example/en/");
        graph[0].GetProperty("name").GetString().ShouldBe("Daily");
        graph[0].GetProperty("publisher").GetProperty("@id").GetString().ShouldBe("https://news.example/#publisher");
        graph[1].GetProperty("@id").GetString().ShouldBe("https://news.example/#publisher");
        graph[2].GetProperty("itemListElement")[0].GetProperty("url").GetString().ShouldBe("https://news.example/en/news/story-1");
    }

    [Fact]
    public async Task EachPageIsItsOwnCanonicalWithThePageInTheTitle()
    {
        var page = await Get("en/", page: "2", pageSize: 2);

        page.Status.ShouldBe(200);
        page.Body.ShouldContain("<title>Daily – page 2</title>");
        page.Body.ShouldContain("<link rel=\"canonical\" href=\"https://news.example/en/?page=2\">");
        page.Body.ShouldNotContain("rel=\"alternate\" hreflang=");
        page.Body.ShouldContain("<a href=\"https://news.example/ar/\" hreflang=\"ar\" lang=\"ar\">"); // the switcher, to the first page
        page.Body.ShouldContain("<a rel=\"prev\" href=\"/en/\">Previous</a><span>Page 2</span></nav>");
        _source.Calls.ShouldContain("lists en All  2 2 card");
        _seo.Calls.ShouldContain("head home en 2");
        // Positions run on from the first page.
        var list = JsonLd(page.Body).GetProperty("@graph")[2].GetProperty("itemListElement");
        list.GetArrayLength().ShouldBe(1);
        list[0].GetProperty("position").GetInt32().ShouldBe(3);

        var first = await Get("en/", pageSize: 2);
        first.Body.ShouldContain("<span>Page 1</span><a rel=\"next\" href=\"/en/?page=2\">Next</a>");
    }

    [Theory]
    [InlineData("1", 301)]
    [InlineData("0", 404)]
    [InlineData("02", 404)]
    [InlineData("two", 404)]
    [InlineData("", 404)]
    [InlineData("9", 404)] // past the last page
    public async Task OnlyAPageThatHasPostsIsAPage(string number, int status)
    {
        var page = await Get("en/politics", page: number);

        page.Status.ShouldBe(status);
        if (status == 301) page.Location.ShouldBe("/en/politics");
    }

    [Fact]
    public async Task ASectionPageIsACollectionWithItsBreadcrumbs()
    {
        var page = await Get("en/politics");

        page.Body.ShouldContain("<title>Politics – Daily</title>");
        page.Body.ShouldContain("<h1>Politics</h1><p class=\"site-intro\">Elections, parliament and government.</p>");
        page.Body.ShouldContain("<li><a href=\"/en/\">Home</a>");
        page.Body.ShouldContain("<li aria-current=\"page\">Politics</li>");
        page.Body.ShouldContain("href=\"/en/politics/feed.xml\"");
        _seo.Calls.ShouldContain("head section en 1 Politics");

        var ld = JsonLd(page.Body);
        ld.GetProperty("@type").GetString().ShouldBe("CollectionPage");
        ld.GetProperty("url").GetString().ShouldBe("https://news.example/en/politics");
        ld.TryGetProperty("about", out _).ShouldBeFalse();
        ld.GetProperty("isPartOf").GetProperty("name").GetString().ShouldBe("Daily");
        var crumbs = ld.GetProperty("breadcrumb").GetProperty("itemListElement");
        crumbs[0].GetProperty("item").GetString().ShouldBe("https://news.example/en/");
        crumbs[1].GetProperty("name").GetString().ShouldBe("Politics");
        ld.GetProperty("mainEntity").GetProperty("@type").GetString().ShouldBe("ItemList");
    }

    private const string Switcher = "<nav class=\"site-langs\"";

    /// <summary>The slug of the other language is used, and the head says nothing: the lists are not translations.</summary>
    [Fact]
    public async Task ASectionOrTagLinksItsOtherLanguagesInTheHeaderOnly()
    {
        _source.Lists[("ar", SiteListKind.Term, "12")] = Samples.List("ar", 2, PoliticsAr with { Slug = "siyasa" });

        var section = (await Get("en/politics")).Body;
        section.ShouldContain("<li><a href=\"https://news.example/ar/siyasa\" hreflang=\"ar\" lang=\"ar\">العربية</a></li><li><span aria-current=\"true\" lang=\"en\">");
        section.ShouldNotContain("rel=\"alternate\" hreflang=");
        (await Get("en/tags/cairo-metro")).Body.ShouldContain("<a href=\"https://news.example/ar/tags/cairo-metro\" hreflang=\"ar\"");
    }

    [Fact]
    public async Task ALanguageWithoutTheListsPageIsNotLinked()
    {
        _source.Lists[("ar", SiteListKind.Term, "12")] = Samples.List("ar", 0, PoliticsAr); // no posts, and not in the menu: 404 there
        _source.Lists.Remove(("ar", SiteListKind.Concept, "kw-9"));

        (await Get("en/politics")).Body.ShouldNotContain(Switcher);
        (await Get("en/tags/cairo-metro")).Body.ShouldNotContain(Switcher);
    }

    [Fact]
    public async Task ASectionAskedByItsIdGoesToItsSlug()
    {
        var page = await Get("en/12", page: "2");

        page.Status.ShouldBe(301);
        page.Location.ShouldBe("/en/politics?page=2");
    }

    [Fact]
    public async Task AnUnknownSectionOrTagIsNotFound()
    {
        (await Get("en/nothing")).Status.ShouldBe(404);
        (await Get("en/tags/nothing")).Status.ShouldBe(404);
    }

    [Fact]
    public async Task ATagPageIsAboutItsConcept()
    {
        var page = await Get("en/tags/cairo-metro");

        _seo.Calls.ShouldContain("head tag en 1 Cairo Metro kw-9");
        page.Body.ShouldContain("href=\"/en/tags/cairo-metro/atom.xml\"");
        var about = JsonLd(page.Body).GetProperty("about");
        about.GetProperty("@type").GetString().ShouldBe("Place");
        about.GetProperty("name").GetString().ShouldBe("Cairo Metro");
        about.GetProperty("sameAs")[0].GetString().ShouldBe("https://www.wikidata.org/wiki/Q1025418");
    }

    [Fact]
    public async Task AThinTagIsNotIndexedButWorks()
    {
        _source.Lists[("en", SiteListKind.Concept, "thin-one")] = Samples.List("en", 1, new SiteSubject("thin", "Thin", "thin-one"));

        var page = await Get("en/tags/thin-one");

        page.Status.ShouldBe(200);
        page.NoIndex.ShouldBeTrue();
        page.Body.ShouldContain(PageInjection.NoIndexMeta);
    }

    [Fact]
    public async Task LangAsksForTheSamePageInThatLanguage()
    {
        (await Get("en/politics", lang: "ar")).Location.ShouldBe("/ar/politics");
        (await Get("en/", lang: "ar")).Location.ShouldBe("/ar/");
    }

    [Fact]
    public async Task ASectionOrTagWithNoPostsIsNotFound()
    {
        _source.Lists[("en", SiteListKind.Term, "basketball")] = Samples.List("en", 0, new SiteSubject("13", "Basketball", "basketball"));
        _source.Lists[("en", SiteListKind.Concept, "nobody")] = Samples.List("en", 0, new SiteSubject("kw-1", "Nobody", "nobody"));
        _source.Lists[("de", SiteListKind.All, null)] = Samples.List("en", 0);

        (await Get("en/basketball")).Status.ShouldBe(404);
        (await Get("en/tags/nobody")).Status.ShouldBe(404);
    }

    [Fact]
    public async Task AHomePageWithNoPostsYetIsStillAPage()
    {
        _source.Lists[("en", SiteListKind.All, null)] = Samples.List("en", 0);

        (await Get("en/")).Status.ShouldBe(200);
    }

    [Fact]
    public async Task ALanguageTheSiteDoesNotHaveIsNotAFolder()
    {
        (await Get("de/")).Status.ShouldBe(404);
        _source.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task WithoutModuleSeoTheSiteWritesItsOwnHeadAndHasNoFeeds()
    {
        _seo.Settings = null;

        var page = await Get("en/politics", page: "2", pageSize: 1);

        page.Body.ShouldContain("<title>Politics – Page 2 – Acme News</title>");
        page.Body.ShouldNotContain("application/rss+xml");
        _seo.Calls.ShouldNotContain(c => c.StartsWith("head"));
        (await Get("en/")).Body.ShouldContain("<h1>Acme News</h1>");
    }

    [Fact]
    public async Task WhenTheHeadCannotBeReadTheSiteWritesItsOwn()
    {
        _seo.Head = _ => throw new SiteSourceException("Module.Seo answered 500.");

        var page = await Get("ar/politics");

        page.Status.ShouldBe(200);
        page.Body.ShouldContain("<title>سياسة – Acme News</title>");
    }

    [Fact]
    public async Task AListThatCannotBeReadIsA503()
    {
        _source.Failure = new SiteSourceException("Content answered 503.");

        (await Get("en/")).Status.ShouldBe(503);
    }

    [Fact]
    public async Task NotIndexableEveryListPageIsNoindexWithTheRibbon()
    {
        _indexable = false;

        var page = await Get("ar/");

        page.NoIndex.ShouldBeTrue();
        page.Body.ShouldContain(PageInjection.NoIndexMeta);
        page.Body.ShouldContain("<body><div class=\"site-staging\" role=\"note\"");
        page.Body.ShouldContain("نسخة تجريبية");
    }

    private static JsonElement JsonLd(string html) =>
        JsonDocument.Parse(LdScript().Match(html).Groups[1].Value).RootElement;

    [GeneratedRegex("<script type=\"application/ld\\+json\">(.*?)</script>", RegexOptions.Singleline)]
    private static partial Regex LdScript();

    private void Recipes(string prefix = "recipes", int posts = 2)
    {
        _source.Kinds.Add(new SitePostKind("post.recipe", prefix, new Dictionary<string, string> { ["en"] = "Recipes", ["ar"] = "وصفات" }));
        _source.Lists[("en", SiteListKind.PostKind, "post.recipe")] = Samples.List("en", posts);
        _source.Lists[("ar", SiteListKind.PostKind, "post.recipe")] = Samples.List("ar", posts);
    }

    [Theory]
    [InlineData("en/recipes", "Recipes")]
    [InlineData("ar/recipes", "وصفات")]
    public async Task AKindWithAListPageHasOneAtItsPrefix(string path, string name)
    {
        Recipes();

        var page = await Get(path);

        page.Status.ShouldBe(200);
        page.Body.ShouldContain($"<h1>{name}</h1>");
        page.Body.ShouldContain($"<link rel=\"canonical\" href=\"https://news.example/{path}\">");
        page.Body.ShouldContain("data-df-display=\"card\"");
        page.Body.ShouldContain("\"@type\":\"CollectionPage\"");
        page.Body.ShouldNotContain("application/rss+xml");
    }

    [Fact]
    public async Task AKindsNameFallsBackToEnglishThenItsKey()
    {
        var kind = new SitePostKind("post.recipe", "recipes", new Dictionary<string, string> { ["EN"] = "Recipes" });

        kind.NameIn("ar").ShouldBe("Recipes");
        (kind with { Names = new Dictionary<string, string>() }).NameIn("ar").ShouldBe("post.recipe");
    }

    [Fact]
    public async Task ASectionOrTagPageAtTheSamePathWins()
    {
        Recipes("politics");
        _source.Kinds.Add(new SitePostKind("post.recipe", "tags/cairo-metro", new Dictionary<string, string>()));

        (await Get("en/politics")).Body.ShouldContain("<h1>Politics</h1>");
        (await Get("en/tags/cairo-metro")).Body.ShouldContain("<h1>Cairo Metro</h1>");
        // Past the section's last page it is still the section's address.
        (await Get("en/politics", page: "9")).Status.ShouldBe(404);
        _source.Calls.ShouldNotContain("kinds");
    }

    [Fact]
    public async Task AKindsPagesAreNumberedAndItsAddressWrittenOneWay()
    {
        Recipes(posts: 3);

        var second = await Get("en/recipes", page: "2", pageSize: 2);
        second.Status.ShouldBe(200);
        second.Body.ShouldContain("<link rel=\"canonical\" href=\"https://news.example/en/recipes?page=2\">");
        (await Get("en/recipes", page: "3", pageSize: 2)).Status.ShouldBe(404);
        (await Get("EN/recipes")).Location.ShouldBe("/en/recipes");
        (await Get("en/recipes/")).Location.ShouldBe("/en/recipes");
        (await Get("en/recipes", lang: "ar")).Location.ShouldBe("/ar/recipes");
    }

    [Fact]
    public async Task APrefixWithASlashListsUnlessAPostIsThere()
    {
        Recipes("food/recipes");

        (await Get("en/food/recipes")).Body.ShouldContain("<h1>Recipes</h1>");
        _source.Publish(Samples.Post(path: "/en/food/recipes"));
        (await Get("en/food/recipes")).Body.ShouldNotContain("<h1>Recipes</h1>");
    }

    [Fact]
    public async Task AKindWithoutPostsAndAnUnknownPrefixAreNotFound()
    {
        Recipes(posts: 0);

        (await Get("en/recipes")).Status.ShouldBe(404);
        (await Get("en/videos")).Status.ShouldBe(404);
    }
}
