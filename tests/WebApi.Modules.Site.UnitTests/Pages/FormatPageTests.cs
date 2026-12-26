using System.Text.Json;
using soft.square.net.WebApi.Modules.Site.UseCases;
using soft.square.net.WebApi.Modules.Site.UseCases.Formats;
using soft.square.net.WebApi.Modules.Site.UseCases.Pages;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;

namespace soft.square.net.WebApi.Modules.Site.UnitTests.Pages;

/// <summary>Formatter F3: the chooser on a post's page, the variants, and the post's features.</summary>
public sealed class FormatPageTests
{
    private readonly FakeSource _source = new();
    private readonly FixedFormats _formats = new(SiteFormats.Of("contextual", 10, ["full", "full-skim", "full-visual"]));
    private readonly SiteOptions _options = new() { Formats = { BeaconUrl = "https://readers.example/v1/formats/beacon" } };

    private Task<SiteResponse> Get(string path, string? format = null, string? lang = null) =>
        Samples.Pages(_source, options: _options, formats: _formats, seo: new FakeSeo { Settings = Samples.SeoSettings(amp: true) })
            .GetAsync(new SiteRequest(path, lang, null, "https://news.example", format), TestContext.Current.CancellationToken);

    private static JsonElement Config(string html)
    {
        const string start = "<script type=\"application/json\" id=\"site-formats\">";
        var from = html.IndexOf(start, StringComparison.Ordinal) + start.Length;
        return JsonDocument.Parse(html[from..html.IndexOf("</script>", from, StringComparison.Ordinal)]).RootElement.Clone();
    }

    [Fact]
    public async Task The_page_carries_the_chooser_and_stays_the_posts_own()
    {
        _source.Publish(Samples.Post(title: "عنوان", document: new
        {
            schemaId = "post.news",
            content = new { headline = "عنوان", body = "<p>كلمة كلمة كلمة</p>", leadImage = "f-1", gallery = new[] { "f-2", "f-3" } },
            children = new object[] { new { schemaId = "block.video", content = new { url = "v" }, children = Array.Empty<object>() } }
        }));

        var page = await Get("news/a-headline");

        page.Status.ShouldBe(200);
        page.NoIndex.ShouldBeFalse();
        page.Body.ShouldContain("<h1>عنوان</h1>"); // the canonical (default template), never a variant
        page.Body.ShouldContain($"<script src=\"{FormatScript.Url}\" defer></script></head>");
        page.ContentSecurityPolicy.ShouldBe(FormatScript.PageCsp(null));
        var config = Config(page.Body);
        config.GetProperty("mode").GetString().ShouldBe("contextual");
        config.GetProperty("beacon").ValueKind.ShouldBe(JsonValueKind.Null); // only in the measure mode
        config.GetProperty("publicId").GetString().ShouldBe("p1");
        config.GetProperty("culture").GetString().ShouldBe("ar");
        config.GetProperty("allowed").EnumerateArray().Select(k => k.GetString()).ShouldBe(["full", "full-skim", "full-visual"]);
        var features = config.GetProperty("features");
        features.GetProperty("kind").GetString().ShouldBe("post.news");
        features.GetProperty("words").GetInt32().ShouldBe(3);
        features.GetProperty("images").GetInt32().ShouldBe(3);
        features.GetProperty("galleries").GetInt32().ShouldBe(1);
        features.GetProperty("videos").GetInt32().ShouldBe(1);
        _source.Calls.ShouldNotContain(c => c.StartsWith("format", StringComparison.Ordinal)); // the server never picks
    }

    [Fact]
    public async Task Measuring_gives_the_beacon_and_lets_the_page_reach_it()
    {
        _source.Publish(Samples.Post());
        _formats.Value = _formats.Value with { Consent = SiteFormats.Measure };

        var page = await Get("news/a-headline");

        Config(page.Body).GetProperty("beacon").GetString().ShouldBe("https://readers.example/v1/formats/beacon");
        page.ContentSecurityPolicy!.ShouldContain("connect-src 'self' https://readers.example;");
    }

    [Fact]
    public async Task A_designed_page_gets_the_chooser_and_AMP_never_does()
    {
        _source.Publish(Samples.Post(path: "/en/news/a-headline", language: "en"));
        _source.Views[("p1", SiteView.Page)] = "<!doctype html><html><head><title>d</title></head><body>designed</body></html>";
        _source.Views[("p1", SiteView.Amp)] = "<!doctype html><html amp><head></head><body>amp</body></html>";

        var page = await Get("en/news/a-headline");
        // The AMP link, then after the breadcrumbs' JSON-LD, and the site's style, before </head>.
        page.Body.ShouldStartWith("<!doctype html><html><head><title>d</title><link rel=\"amphtml\" href=\"https://news.example/amp/en/news/a-headline\"><script type=\"application/ld+json\">");
        page.Body.ShouldContain("</style><script type=\"application/json\" id=\"site-formats\">");
        page.Body.ShouldContain("</nav>designed<footer class=\"site-foot\">");
        page.ContentSecurityPolicy.ShouldBeNull();

        var amp = await Get("amp/en/news/a-headline");
        amp.Body.ShouldNotContain("site-formats");
        amp.Body.ShouldEndWith("</head><body>amp</body></html>");
    }

    [Fact]
    public async Task Off_leaves_the_page_as_it_was()
    {
        _source.Publish(Samples.Post());
        _formats.Value = _formats.Value with { Consent = SiteFormats.Off };

        var page = await Get("news/a-headline");

        page.Body.ShouldNotContain("site-formats");
        page.ContentSecurityPolicy.ShouldBe(DefaultTemplate.PageCsp);
        (await Get("news/a-headline", "full-skim")).Status.ShouldBe(404);
    }

    [Fact]
    public async Task A_variant_is_the_format_rendered_and_not_indexed()
    {
        _source.Publish(Samples.Post(language: "ar"));
        // The render's own robots meta and canonical link give way to the site's: one of each, the canonical the post's page.
        _source.Formats[("p1", "full-skim")] = "<!doctype html><html><head><title>s</title><META name='robots' content='noindex'>"
            + "<link rel=\"canonical\" href=\"https://elsewhere.example/x?format=full-skim\"></head><body>skim</body></html>";

        var variant = await Get("news/a-headline", "full-skim");

        variant.Status.ShouldBe(200);
        variant.NoIndex.ShouldBeTrue();
        variant.Body.ShouldBe("<!doctype html><html><head><title>s</title><meta name=\"robots\" content=\"noindex\">"
            + "<link rel=\"canonical\" href=\"https://news.example/news/a-headline\"></head><body>skim</body></html>");
        _source.Calls.ShouldContain("format p1 ar full-skim");

        var none = await Get("news/a-headline", "full-visual"); // the kind has no such display: nothing to swap in, not a failing request
        (none.Status, none.Body, none.ContentType).ShouldBe((204, "", null));
        (await Get("news/a-headline", "full-listen")).Status.ShouldBe(404); // not one of the site's formats
        (await Get("news/a-headline", "Full-Skim")).Status.ShouldBe(404);
        (await Get("news/never", "full-skim")).Status.ShouldBe(404);
        var standard = await Get("news/a-headline", "full", "ar");
        (standard.Status, standard.Location).ShouldBe((301, "/news/a-headline?lang=ar"));
    }

    [Fact]
    public async Task The_script_is_served_from_its_own_address()
    {
        var script = await Get(FormatScript.File);

        script.Status.ShouldBe(200);
        script.ContentType.ShouldBe(FormatScript.ContentType);
        script.Caching.ShouldBe(SiteCaching.Immutable);
        script.Body.ShouldContain("site-formats");
        script.Body.ShouldNotContain("/*");
    }

    [Fact]
    public void The_config_cannot_end_its_script_block()
    {
        var html = FormatScript.Inject("<html><head></head><body></body></html>", new FormatScript.Config("contextual", 10, ["full"], null,
            "p1", "ar", new PostFeatures("</script><script>alert(1)</script>", 1, 0, 0, 0, 0)));

        html.ShouldNotContain("</script><script>alert");
        html.ShouldContain("\\u003C/script\\u003E");
    }

    [Theory]
    [InlineData("measure", 10, "measure", 10)]
    [InlineData("ALWAYS", 99, "contextual", 50)]
    [InlineData(null, -5, "contextual", 0)]
    public void Settings_keep_known_values_only(string? consent, int exploration, string mode, int share)
    {
        var formats = SiteFormats.Of(consent, exploration, ["full", " FULL-SKIM ", "full-skim", "full.skim", "card", null, "full-long-read"]);

        (formats.Consent, formats.Exploration).ShouldBe((mode, share));
        formats.Allowed.ShouldBe(["full", "full-skim", "full-long-read"]);
    }

    [Fact]
    public void Words_are_counted_without_markup_or_ids()
    {
        var post = Samples.Post(document: new
        {
            schemaId = "post.article",
            content = new { headline = "Three words here", body = "<p>One <strong>two</strong> three.</p><p>Four</p>", leadImage = "f-1", podcastEpisode = "a-1" },
            children = new object[]
            {
                new { schemaId = "block.text", content = new { text = "Five six" }, children = Array.Empty<object>() },
                new { schemaId = "block.image", content = new { asset = "f-9" }, children = Array.Empty<object>() }
            }
        });

        PostFeatures.Of(post).ShouldBe(new PostFeatures("post.article", 9, 2, 0, 0, 1));
        PostFeatures.Of(Samples.Post(document: new { schemaId = "post.news", content = new { }, children = Array.Empty<object>() }, body: "A plain body"))
            .Words.ShouldBe(3);
    }
}
