using soft.square.net.WebApi.Modules.Site.Web;

namespace soft.square.net.WebApi.Modules.Site.IntegrationTests.Web;

/// <summary>The checks on a posted form before it reaches a module: where it came from, and how big it is.</summary>
public sealed class ModulePagePostTests
{
    [Theory]
    [InlineData("", "", "news.example", true)] // a plain client: no browser, no session to abuse
    [InlineData("https://news.example", "same-origin", "news.example", true)]
    [InlineData("https://news.example", "", "news.example:443", true)]
    [InlineData("http://news.example:8080", "", "news.example:8080", true)]
    [InlineData("https://evil.example", "cross-site", "news.example", false)]
    [InlineData("https://evil.example", "", "news.example", false)]
    [InlineData("", "cross-site", "news.example", false)]
    [InlineData("", "same-site", "news.example", false)]
    [InlineData("null", "", "news.example", false)]
    [InlineData("https://news.example.evil.example", "", "news.example", false)]
    [InlineData("https://news.example", "", null, false)]
    public void The_post_must_come_from_the_sites_own_pages(string origin, string fetchSite, string? host, bool allowed) =>
        ModulePagePost.IsSameSite(origin, fetchSite, host).ShouldBe(allowed);

    [Fact]
    public void Fields_are_forwarded_whole_or_the_post_is_refused()
    {
        ModulePagePost.Fields([new("name", "منى"), new("message", "line\nbreak")])!.Count.ShouldBe(2);
        ModulePagePost.Fields(Enumerable.Range(0, 31).Select(i => new KeyValuePair<string, string>("f" + i, "x"))).ShouldBeNull();
        ModulePagePost.Fields([new(new string('n', 65), "x")]).ShouldBeNull();
        ModulePagePost.Fields([new("name", new string('v', 2001))]).ShouldBeNull();
        ModulePagePost.Fields([new("na\0me", "x")]).ShouldBeNull();
    }
}
