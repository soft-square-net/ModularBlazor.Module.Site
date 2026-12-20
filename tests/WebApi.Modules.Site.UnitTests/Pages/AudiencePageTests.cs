using soft.square.net.WebApi.Modules.Site.UseCases;
using soft.square.net.WebApi.Modules.Site.UseCases.Audience;
using soft.square.net.WebApi.Modules.Site.UseCases.Pages;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;

namespace soft.square.net.WebApi.Modules.Site.UnitTests.Pages;

/// <summary>The newsletter pages: off by default, two unticked boxes with the service's own wording, buttons not page loads.</summary>
public sealed class AudiencePageTests
{
    private const string Token = "abc123.DEF_456-xyz";
    private readonly FakeSource _source = new();
    private readonly FakeAudience _audience = new();

    private Task<SiteResponse> Get(string path, bool enabled = true, string? token = null, string? acceptLanguage = null,
        IAudienceSource? audience = null, string? privacy = null, string? optOut = null)
    {
        var options = new SiteOptions { CacheSeconds = 0, Audience = { Enabled = enabled, PrivacyUrl = privacy ?? "", Uid2OptOutUrl = optOut ?? "" } };
        return Samples.Pages(_source, options: options, audience: audience ?? _audience)
            .GetAsync(new SiteRequest(path) { Host = "news.example", Token = token, AcceptLanguage = acceptLanguage, SiteName = "Daily" },
                TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task OffByDefaultEveryNewsletterPageIsNotFound()
    {
        foreach (var path in new[] { "newsletter", "newsletter/confirm", "ar/newsletter", "newsletter/unsubscribe", "newsletter/ad-id" })
            (await Get(path, enabled: false, token: Token)).Status.ShouldBe(404);
        new SiteOptions().Audience.Enabled.ShouldBeFalse();
        _audience.WordingLanguages.ShouldBeEmpty();
    }

    /// <summary>Without the newsletter pages their addresses are the site's own, as a section's called "newsletter".</summary>
    [Fact]
    public async Task OffASectionCalledNewsletterIsReached()
    {
        _source.Lists[("en", SiteListKind.Term, "newsletter")] = Samples.List("en", 2, new SiteSubject("t1", "Newsletter", "newsletter"));

        var page = await Get("en/newsletter", enabled: false);

        page.Status.ShouldBe(200);
        page.Body.ShouldContain("Story 1");
    }

    [Fact]
    public async Task OffAPostUnderNewsletterIsReached()
    {
        _source.Publish(Samples.Post(path: "/newsletter/confirm"));

        (await Get("newsletter/confirm", enabled: false, token: Token)).Status.ShouldBe(200);
    }

    [Fact]
    public async Task WithoutTheAudienceServiceTheSignupIsNotFound()
    {
        _audience.Wording = null;
        (await Get("newsletter")).Status.ShouldBe(404);
    }

    [Fact]
    public async Task TheFormShowsTheServicesWordingAndItsVersionWithNothingTicked()
    {
        var page = await Get("en/newsletter");

        page.Status.ShouldBe(200);
        page.Body.ShouldContain("Send me the newsletter.");
        page.Body.ShouldContain("Use my email as an anonymous ad ID.");
        page.Body.ShouldContain("data-version=\"v-test\"");
        page.Body.ShouldNotContain(" checked");
        page.Body.ShouldNotContain("checked>");
        page.Body.ShouldContain("id=\"aud-adid\" name=\"adId\" type=\"checkbox\" disabled");
        page.Body.ShouldContain("name=\"referrer\" content=\"no-referrer\"");
        page.NoIndex.ShouldBeTrue();
        page.Caching.ShouldBe(SiteCaching.Never);
        _audience.WordingLanguages.ShouldBe(["en"]);
    }

    [Fact]
    public async Task ThePolicyAllowsOnlyTheOwnScriptByNonceAndOwnConnections()
    {
        var page = await Get("newsletter");
        var nonce = System.Text.RegularExpressions.Regex.Match(page.ContentSecurityPolicy!, "'nonce-([^']+)'").Groups[1].Value;

        nonce.ShouldNotBeEmpty();
        page.Body.ShouldContain("<script nonce=\"" + nonce + "\">");
        page.ContentSecurityPolicy.ShouldContain("default-src 'none'");
        page.ContentSecurityPolicy.ShouldContain("connect-src 'self'");
        page.ContentSecurityPolicy.ShouldNotContain("unsafe-eval");
        (await Get("newsletter")).ContentSecurityPolicy.ShouldNotBe(page.ContentSecurityPolicy);
    }

    [Fact]
    public async Task ArabicFollowsTheFolderAndTheBrowser()
    {
        var folder = await Get("ar/newsletter");
        folder.Body.ShouldContain("lang=\"ar\" dir=\"rtl\"");
        folder.Body.ShouldContain("اشترك");
        _audience.WordingLanguages.ShouldBe(["ar"]);

        var browser = await Get("newsletter", acceptLanguage: "ar,en;q=0.8");
        browser.Body.ShouldContain("dir=\"rtl\"");
        (await Get("newsletter", acceptLanguage: "fr")).Body.ShouldContain("lang=\"en\"");
    }

    [Theory]
    [InlineData("newsletter/confirm", "data-action=\"confirm\"")]
    [InlineData("newsletter/unsubscribe", "data-action=\"unsubscribe\"")]
    [InlineData("newsletter/unsubscribe", "data-action=\"withdraw-ad-id\"")]
    [InlineData("newsletter/ad-id", "data-action=\"withdraw-ad-id\"")]
    public async Task LinkPagesActOnAButtonNeverOnLoad(string path, string button)
    {
        var page = await Get(path, token: Token);

        page.Body.ShouldContain(button);
        page.Body.ShouldContain("data-token=\"" + Token + "\"");
        _audience.WordingLanguages.ShouldBeEmpty(); // opening the page asks the service for nothing
    }

    [Theory]
    [InlineData(null)]
    [InlineData("a b")]
    [InlineData("\"><script>alert(1)</script>")]
    [InlineData("tok/en")]
    public async Task ABadTokenShowsTheBadLinkMessageAndNoButton(string? token)
    {
        var page = await Get("newsletter/confirm", token: token);

        page.Status.ShouldBe(200);
        page.Body.ShouldContain("class=\"bad\"");
        page.Body.ShouldNotContain("<button type=\"button\"");
        page.Body.ShouldNotContain("data-token");
        page.Body.ShouldNotContain("alert(1)");
    }

    [Fact]
    public async Task LinksAreHttpsOrSitePathsOnly()
    {
        var good = await Get("newsletter", privacy: "/privacy");
        good.Body.ShouldContain("href=\"/privacy\"");
        (await Get("newsletter", privacy: "javascript:alert(1)")).Body.ShouldNotContain("javascript:");
        (await Get("newsletter", privacy: "//evil.example/x")).Body.ShouldNotContain("evil.example");
        (await Get("newsletter/ad-id", token: Token, optOut: "https://optout.example/o")).Body.ShouldContain("href=\"https://optout.example/o\"");
        (await Get("newsletter/ad-id", token: Token, optOut: "http://optout.example/o")).Body.ShouldNotContain("optout.example");
    }

    [Fact]
    public async Task AFailingServiceIsA503NotANotFound()
    {
        _audience.Failure = new SiteSourceException("down");
        (await Get("newsletter")).Status.ShouldBe(503);
    }

    [Fact]
    public async Task TheScriptKeepsTheAdIdRecordInTheBrowserAndNeverSendsTheHashOrAnyEmailElsewhere()
    {
        var script = (await Get("newsletter")).Body;

        script.ShouldContain("mudtail.audience.v1");          // the record MudTail's ads plugin reads
        script.ShouldContain("crypto.subtle.digest('SHA-256'"); // the hash is made in the browser
        script.ShouldContain("adOn?hash(email)");              // only when the separate ad-ID box was ticked
        script.ShouldContain("activate(!!j.adId)");           // active only after the confirmation
        script.ShouldContain("forget();say(");                 // opt-out deletes it
        script.ShouldNotContain("emailHash");
    }
}
