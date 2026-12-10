using soft.square.net.WebApi.Modules.Site.UseCases;
using soft.square.net.WebApi.Modules.Site.UseCases.Pages;

namespace soft.square.net.WebApi.Modules.Site.UnitTests.Pages;

/// <summary>
/// Not a test of behaviour: the real newsletter pages (and the CSP that goes with each) written to a folder, for the browser lab in
/// Module.Audience (<c>lab/</c>), which serves them to a real browser. Does nothing unless <c>SITE_LAB_PAGES_DIR</c> names a folder.
/// </summary>
public sealed class AudiencePageDump
{
    public const string Variable = "SITE_LAB_PAGES_DIR";
    private const string Token = "abc123.DEF_456-xyz";

    [Fact]
    public async Task WritesThePagesTheLabServes()
    {
        var folder = Environment.GetEnvironmentVariable(Variable);
        if (string.IsNullOrWhiteSpace(folder)) return;
        Directory.CreateDirectory(folder);

        var options = new SiteOptions { CacheSeconds = 0, Audience = { Enabled = true } };
        var pages = Samples.Pages(new FakeSource(), options: options, audience: new FakeAudience());
        foreach (var (name, path, token) in new[]
                 {
                     ("signup-en", "newsletter", (string?)null), ("signup-ar", "ar/newsletter", null), ("confirm", "newsletter/confirm", Token),
                     ("unsubscribe", "newsletter/unsubscribe", Token), ("ad-id", "newsletter/ad-id", Token)
                 })
        {
            var response = await pages.GetAsync(new SiteRequest(path) { Host = "news.example", Token = token, SiteName = "Daily" }, TestContext.Current.CancellationToken);
            response.Status.ShouldBe(200);
            await File.WriteAllTextAsync(Path.Combine(folder, name + ".html"), response.Body, TestContext.Current.CancellationToken);
            await File.WriteAllTextAsync(Path.Combine(folder, name + ".csp.txt"), response.ContentSecurityPolicy ?? "", TestContext.Current.CancellationToken);
        }
    }
}
