using soft.square.net.WebApi.Modules.Site.UseCases.Pages;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;
using soft.square.net.WebApi.Modules.Site.UseCases.Templates;

namespace soft.square.net.WebApi.Modules.Site.UnitTests.Pages;

public class ListBlocksTests
{
    private static readonly SiteImage Picture = new("https://news.example/api/storage/public/acme/f1/1280x720/sea.jpg?v=1",
        new Dictionary<string, IReadOnlyList<(int, int)>> { ["4:3"] = [(960, 720), (320, 240)], ["16:9"] = [(640, 360)] });

    private readonly FakeSource _source = new();
    private readonly FakeTemplates _templates = new();

    public ListBlocksTests()
    {
        var all = Samples.List("en", 10);
        _source.Lists[("en", SiteListKind.All, null)] = all with { Items = [.. all.Items.Select((p, i) => i is 2 or 5 ? p with { Image = Picture } : p)] };
        _source.Lists[("en", SiteListKind.Term, "sport")] = Samples.List("en", 2, new SiteSubject("9", "Sport", "sport"));
    }

    private static LayoutRegion Posts(string? block, int limit, string source = "latest", string? value = null, string? title = null, int width = 12) =>
        new(RegionTypes.Posts, width, Limit: limit, Source: source, Value: value, Title: title, Block: block);

    private async Task<string> Home(params LayoutRegion[][] rows)
    {
        _templates.Pages["home"] = new PageLayout(rows);
        return (await Samples.Pages(_source, templates: _templates).GetAsync(new SiteRequest("en/", BaseUrl: "https://news.example") { SiteName = "Acme" },
            TestContext.Current.CancellationToken)).Body;
    }

    private static string Section(string html, string block)
    {
        var from = html.IndexOf($"<section class=\"sb sb-{block}\"", StringComparison.Ordinal);
        from.ShouldBeGreaterThan(-1, block);
        return html[from..html.IndexOf("</section>", from, StringComparison.Ordinal)];
    }

    [Fact]
    public async Task TheLeadPicksTheNewestStoryWithAPictureBeforeTheColumnBesideIt()
    {
        var html = await Home([Posts("list", 3, width: 4), Posts("lead", 1, width: 8)], [new(RegionTypes.Main, 12, Block: "cards")]);

        Section(html, "lead").ShouldContain("Story 3");
        Section(html, "list").ShouldContain("Story 1");
        Section(html, "list").ShouldContain("Story 4");
        Section(html, "list").ShouldNotContain("Story 3");
        html.IndexOf("sb-list\"", StringComparison.Ordinal).ShouldBeLessThan(html.IndexOf("sb-lead\"", StringComparison.Ordinal)); // columns stay in the template's order
        Section(html, "cards").ShouldContain("Story 5");
        html.ShouldContain("<h1 class=\"site-sr\">");
    }

    [Fact]
    public async Task APictureIsAskedInTheBlocksCrop()
    {
        var html = Section(await Home([Posts("lead", 1)], [new(RegionTypes.Main, 12)]), "lead");

        html.ShouldContain("src=\"https://news.example/api/storage/public/acme/f1/960x720/sea.jpg?v=1\"");
        html.ShouldContain("/320x240/sea.jpg?v=1 320w, ");
        Picture.At("1:1", 320).ShouldBe(Picture.Url); // no such crop
        Picture.SrcSet("16:9").ShouldBeNull();        // one size only
        new SiteImage("https://cdn.example/a.jpg", Picture.Crops).At("4:3", 320).ShouldBe("https://cdn.example/a.jpg");
    }

    [Fact]
    public async Task ASectionsBlockLinksItsPageIsInTheMenuAndIsNotLeftHalfEmpty()
    {
        // The section's two posts (p1, p2) are already on the page.
        var html = await Home([Posts("list", 2)], [Posts("digest", 2, "term", "sport", "Sport")], [new(RegionTypes.Main, 12)]);

        var digest = Section(html, "digest");
        digest.ShouldContain("<h2 class=\"sb-head\"><a href=\"/en/sport\">Sport</a></h2>");
        digest.ShouldContain("Story 1");
        digest.ShouldContain("Story 2");
        html.ShouldContain("<li><a href=\"/en/\" aria-current=\"page\">Home</a></li><li><a href=\"/en/sport\">Sport</a></li>");
    }

    private async Task<string> SectionPage(string path, string? page, params LayoutRegion[][] rows)
    {
        _templates.Pages["section"] = _templates.Pages["tag"] = _templates.Pages["post"] = new PageLayout(rows);
        return (await Samples.Pages(_source, templates: _templates).GetAsync(
            new SiteRequest(path, BaseUrl: "https://news.example") { SiteName = "Acme", Page = page }, TestContext.Current.CancellationToken)).Body;
    }

    [Fact]
    public async Task ASectionOpensWithItsOwnPostsAndItsListGoesOnWithoutThem()
    {
        var sport = Samples.List("en", 10, new SiteSubject("9", "Sport", "sport"));
        // Story 6 has a picture but stands on page 2: the lead does not take it from there.
        _source.Lists[("en", SiteListKind.Term, "sport")] = sport with { Items = [.. sport.Items.Select((p, i) => i is 2 or 5 ? p with { Image = Picture } : p)] };
        LayoutRegion[][] rows = [[Posts("lead", 1, "page", width: 8), Posts("list", 2, "page", title: "More", width: 4)], [new(RegionTypes.Main, 12, Limit: 5, Block: "cards")]];

        var html = await SectionPage("en/sport", null, rows);

        Section(html, "lead").ShouldContain("Story 3");
        Section(html, "list").ShouldContain("Story 1");
        Section(html, "list").ShouldContain("<h2 class=\"sb-head\">More</h2>"); // no link to the page it is on
        var cards = Section(html, "cards");
        cards.ShouldContain("Story 4");
        cards.ShouldContain("Story 5");
        foreach (var n in new[] { 1, 2, 3, 6 }) cards.ShouldNotContain($"Story {n}<");
        html.ShouldContain("<h1>Sport</h1>");

        var second = await SectionPage("en/sport", "2", rows);
        second.ShouldContain("Story 6<");
        second.ShouldNotContain("sb-lead\"");
    }

    [Fact]
    public async Task ASectionWithFewPostsShowsEachOnceAndNoEmptyRow()
    {
        var html = await SectionPage("en/sport", null, [Posts("feature", 3, "page")], [Posts("digest", 2, "page")], [new(RegionTypes.Main, 12)]);

        html.Split("/en/news/story-1\">Story 1").Length.ShouldBe(2);
        Section(html, "feature").ShouldContain("Story 2");
        html.ShouldNotContain("sb-digest\"");
        html.ShouldNotContain("<ul class=\"site-list\">");
        html.Split("class=\"site-row\"").Length.ShouldBe(2);
    }

    [Fact]
    public async Task APostHasNoPostsOfItsOwn()
    {
        var post = Samples.Post();
        _source.Publish(post);

        var html = await SectionPage(post.CanonicalPath!.TrimStart('/'), null, [new(RegionTypes.Main, 12)], [Posts("cards", 3, "page")]);

        html.ShouldNotContain("sb-cards\"");
    }

    [Theory]
    [InlineData("lead")]
    [InlineData("list")]
    [InlineData("digest")]
    [InlineData("cards")]
    [InlineData("feature")]
    [InlineData("carousel")]
    [InlineData("reel")]
    public async Task EveryBlockShowsItsPostsEncodedAndIsReadFromTheModulesAnswer(string block)
    {
        _source.Lists[("en", SiteListKind.All, null)] = Samples.List("en", 0) with { Total = 1, Items = [new SiteListEntry("x", "A <b> & c", "<i>s</i>", "/en/news/x", default)] };
        _templates.Pages["home"] = PageLayout.Parse("""{"rows":[{"regions":[{"type":"posts","width":12,"block":"{{block}}","source":{"kind":"latest"}}]},{"regions":[{"type":"main"}]}]}""".Replace("{{block}}", block));

        var html = Section((await Samples.Pages(_source, templates: _templates).GetAsync(new SiteRequest("en/", BaseUrl: "https://news.example"),
            TestContext.Current.CancellationToken)).Body, block);

        html.ShouldContain("<a href=\"/en/news/x\">A &lt;b&gt; &amp; c</a>");
        html.ShouldNotContain("<i>");
    }

    [Fact]
    public void AnUnknownBlockIsAPlainList() =>
        PageLayout.Parse("""{"rows":[{"regions":[{"type":"main","block":"wall"}]}]}""").Main!.Block.ShouldBeNull();
}
