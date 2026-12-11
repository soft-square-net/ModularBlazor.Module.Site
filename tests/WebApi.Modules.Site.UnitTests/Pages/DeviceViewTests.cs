using soft.square.net.WebApi.Modules.Site.UseCases.Pages;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;

namespace soft.square.net.WebApi.Modules.Site.UnitTests.Pages;

public sealed class DeviceViewTests
{
    private const string Iphone = "Mozilla/5.0 (iPhone; CPU iPhone OS 17_0 like Mac OS X) AppleWebKit/605.1.15 Mobile/15E148 Safari/604.1";
    private const string AndroidPhone = "Mozilla/5.0 (Linux; Android 14; Pixel 8) AppleWebKit/537.36 Chrome/120.0 Mobile Safari/537.36";
    private const string AndroidTablet = "Mozilla/5.0 (Linux; Android 14; SM-X900) AppleWebKit/537.36 Chrome/120.0 Safari/537.36";
    private const string Ipad = "Mozilla/5.0 (iPad; CPU OS 17_0 like Mac OS X) AppleWebKit/605.1.15 Mobile/15E148 Safari/604.1";
    private const string Windows = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/120.0 Safari/537.36";

    private readonly FakeSource _source = new();
    private readonly FakeState _state = new();

    [Theory]
    [InlineData("?1", Windows, SiteView.Mobile)] // the hint wins over the user agent
    [InlineData("?0", Iphone, SiteView.Desktop)]
    [InlineData("?0", Windows, SiteView.Desktop)]
    [InlineData("?0", AndroidTablet, SiteView.Tablet)] // a tablet's hint says "not mobile"
    [InlineData(" ?1 ", null, SiteView.Mobile)]
    public void TheClientHintDecidesPhoneOrNot(string? hint, string? userAgent, SiteView expected) =>
        DeviceViews.Pick(hint, userAgent).ShouldBe(expected);

    [Theory]
    [InlineData(Iphone, SiteView.Mobile)]
    [InlineData(AndroidPhone, SiteView.Mobile)]
    [InlineData(AndroidTablet, SiteView.Tablet)]
    [InlineData(Ipad, SiteView.Tablet)]
    [InlineData(Windows, SiteView.Desktop)]
    [InlineData("", SiteView.Desktop)]
    [InlineData(null, SiteView.Desktop)]
    public void WithoutAHintTheUserAgentDecides(string? userAgent, SiteView expected) =>
        DeviceViews.Pick(null, userAgent).ShouldBe(expected);

    private async Task<SiteResponse> Get(SiteView device) =>
        await Samples.Pages(_source, _state).GetAsync(
            new SiteRequest("news/a-headline", null, null, "https://news.example") { Device = device }, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(SiteView.Mobile)]
    [InlineData(SiteView.Tablet)]
    [InlineData(SiteView.Desktop)]
    public async Task AResponsiveDesignMakesOneRequestWithoutAViewForEveryDevice(SiteView device)
    {
        _source.Publish(Samples.Post(language: "en"));
        _source.Views[("p1", SiteView.Page)] = "<!doctype html><html><body>responsive</body></html>";

        var page = await Get(device);

        page.Body.ShouldContain("responsive");
        page.VariesByView.ShouldBeFalse();
        _source.Calls.Where(c => c.EndsWith(" p1 en")).ShouldBe(["Page p1 en"]);
    }

    [Theory]
    [InlineData(SiteView.Mobile, "mobile page", new[] { "Page p1 en" })]
    [InlineData(SiteView.Tablet, "tablet page", new[] { "Page p1 en", "Tablet p1 en" })]
    [InlineData(SiteView.Desktop, "desktop page", new[] { "Page p1 en", "Desktop p1 en" })]
    public async Task APerViewDesignGivesEachDeviceItsOwnPageAndVaries(SiteView device, string body, string[] calls)
    {
        _source.Publish(Samples.Post(language: "en"));
        _source.PerView.Add("p1");
        _source.Views[("p1", SiteView.Page)] = "<!doctype html><html><body>mobile page</body></html>";
        _source.Views[("p1", SiteView.Tablet)] = "<!doctype html><html><body>tablet page</body></html>";
        _source.Views[("p1", SiteView.Desktop)] = "<!doctype html><html><body>desktop page</body></html>";

        var page = await Get(device);

        page.Body.ShouldContain(body);
        page.VariesByView.ShouldBeTrue();
        _source.Calls.Where(c => c.EndsWith(" p1 en")).ShouldBe(calls);
    }

    [Fact]
    public async Task TheAmpPageDoesNotDependOnTheDevice()
    {
        _source.Publish(Samples.Post(path: "/en/news/hello", language: "en"));
        _source.PerView.Add("p1");
        _source.Views[("p1", SiteView.Amp)] = "<html amp><head></head><body>amp</body></html>";

        var page = await Samples.Pages(_source, _state, seo: new FakeSeo { Settings = Samples.SeoSettings(amp: true) }).GetAsync(
            new SiteRequest("amp/en/news/hello", null, null, "https://news.example") { Device = SiteView.Desktop }, TestContext.Current.CancellationToken);

        page.Body.ShouldContain("amp");
        page.VariesByView.ShouldBeFalse();
        _source.Calls.ShouldNotContain("Desktop p1 en");
    }
}
