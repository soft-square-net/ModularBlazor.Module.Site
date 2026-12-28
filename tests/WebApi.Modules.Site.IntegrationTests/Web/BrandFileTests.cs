using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using soft.square.net.WebApi.Modules.Site.Infrastructure.Files;
using soft.square.net.WebApi.Modules.Site.IntegrationTests.Http;
using soft.square.net.WebApi.Modules.Site.UseCases;
using soft.square.net.WebApi.Modules.Site.UseCases.Brand;
using soft.square.net.WebApi.Modules.Site.Web;

namespace soft.square.net.WebApi.Modules.Site.IntegrationTests.Web;

/// <summary>The brand folder on disk, and its files over HTTP.</summary>
public sealed class BrandFileTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("site-brand-").FullName;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public BrandFileTests()
    {
        Write("secret.css", "root");
        Write("acme/logo.svg", "<svg/>");
        Write("acme/brand.css", "a{}");
        Write("acme/kufi.woff2", "wOF2");
        Write("acme/notes.txt", "no");
        Write("globex/brand.css", "b{}");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private void Write(string name, string text)
    {
        var path = Path.Combine(_root, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private BrandFolder Brand(string tenant = "acme", string? root = null) =>
        new(new ContentSiteSourceTests.TestTenant(tenant), new ContentSiteSourceTests.Monitor(new SiteOptions { BrandFolder = root ?? _root }));

    [Fact]
    public void ABrandIsTheFilesOfTheTenantsFolder()
    {
        var brand = Brand().Current()!;

        brand.Logo.ShouldNotBeNull().ShouldStartWith("/_brand/logo.svg?v=");
        brand.Stylesheet.ShouldNotBeNull().ShouldStartWith("/_brand/brand.css?v=");
        brand.DarkLogo.ShouldBeNull();
        brand.Icon.ShouldBeNull();

        Write("acme/brand.css", "a{color:red}");
        Brand().Current()!.Stylesheet.ShouldNotBe(brand.Stylesheet);
    }

    [Fact]
    public void NoSettingNoFolderOrAStrangeTenantIsNoBrand()
    {
        Brand(root: "").Current().ShouldBeNull();
        Brand(root: "relative/folder").Current().ShouldBeNull();
        Brand("initech").Current().ShouldBeNull();
        Brand("..").Current().ShouldBeNull();
    }

    [Theory]
    [InlineData("../secret.css")]
    [InlineData("..\\secret.css")]
    [InlineData("../globex/brand.css")]
    [InlineData("notes.txt")]
    [InlineData(".hidden.css")]
    [InlineData("brand.css\n")]
    [InlineData("missing.css")]
    [InlineData("")]
    public void OnlyTheTenantsOwnBrandFilesAreServed(string name) => Brand().FileAt(name).ShouldBeNull();

    [Fact]
    public async Task TheFilesAreServedWithTheirTypeAndKept()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddScoped<ISiteBrand>(_ => Brand());
        await using var app = builder.Build();
        BrandFile.Map(app);
        await app.StartAsync(Ct);
        using var client = app.GetTestClient();

        var css = await client.GetAsync("/web/_brand/brand.css?v=1", Ct);
        css.StatusCode.ShouldBe(HttpStatusCode.OK);
        css.Content.Headers.ContentType!.ToString().ShouldBe("text/css; charset=utf-8");
        css.Headers.CacheControl!.ToString().ShouldContain("max-age=31536000");
        css.Headers.GetValues("X-Content-Type-Options").ShouldBe(["nosniff"]);
        (await css.Content.ReadAsStringAsync(Ct)).ShouldBe("a{}");

        var svg = await client.GetAsync("/web/_brand/logo.svg", Ct);
        svg.Content.Headers.ContentType!.MediaType.ShouldBe("image/svg+xml");
        svg.Headers.CacheControl!.MaxAge.ShouldBe(TimeSpan.FromHours(1));
        svg.Headers.GetValues("Content-Security-Policy").Single().ShouldContain("sandbox");

        (await client.GetAsync("/web/_brand/kufi.woff2", Ct)).Content.Headers.ContentType!.MediaType.ShouldBe("font/woff2");
        (await client.GetAsync("/web/_brand/notes.txt", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await client.GetAsync("/web/_brand/..%2F..%2Fsecret.css", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
