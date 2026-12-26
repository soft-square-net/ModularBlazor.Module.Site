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
