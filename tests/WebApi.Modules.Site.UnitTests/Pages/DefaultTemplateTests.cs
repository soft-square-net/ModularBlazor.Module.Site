using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using soft.square.net.WebApi.Modules.Site.UseCases.Pages;

namespace soft.square.net.WebApi.Modules.Site.UnitTests.Pages;

public sealed class DefaultTemplateTests
{
    private static readonly DefaultTemplate Template = new(new RichTextSanitizer());

    private static string Render(object document, string title = "T", string? body = null, bool amp = false) =>
        Template.Post(Samples.Post(title: title, document: document, body: body), "en", amp, "/news/a", "/amp/p1/a");

    /// <summary>
    /// Reads the page as a browser would: nothing that runs, loads or submits may come out of a post's values. The only
    /// elements allowed to do any of that are the template's own.
    /// </summary>
    private static void ShouldBeHarmless(string html, bool amp = false)
    {
        var page = new HtmlParser().ParseDocument(html);
        page.QuerySelectorAll("script").Select(s => s.GetAttribute("src"))
            .ShouldBe(amp ? ["https://cdn.ampproject.org/v0.js"] : []);
        page.QuerySelectorAll("iframe,object,embed,svg,math,form,input,button,img,video,audio,base,frame,template").ShouldBeEmpty();
        page.QuerySelectorAll("meta[http-equiv]").ShouldBeEmpty();
        page.QuerySelectorAll("link").Select(l => l.GetAttribute("rel")).ShouldBeSubsetOf(["canonical", "amphtml"]);
        page.QuerySelectorAll("style").Length.ShouldBe(amp ? 3 : 1);
        foreach (var element in page.All)
        foreach (var attribute in element.Attributes)
        {
            attribute.Name.ShouldNotStartWith("on");
            // The template's own two classes are the only ones.
            if (element.Closest("article") is not null && !(attribute.Name == "class" && attribute.Value is "meta" or "summary"))
                attribute.Name.ShouldNotBeOneOf("style", "class", "id", "src", "srcdoc", "formaction", "name", "target");
            if (attribute.Name is "href")
            {
                var url = new string(attribute.Value.Where(c => c > ' ').ToArray()).ToLowerInvariant();
                url.ShouldNotStartWith("javascript:");
                url.ShouldNotStartWith("data:");
                url.ShouldNotStartWith("vbscript:");
            }
        }
    }

    [Theory]
    [InlineData("<script>alert(1)</script>")]
    [InlineData("<p>a</p><SCRIPT SRC=//evil.example/x.js></SCRIPT>")]
    [InlineData("<img src=x onerror=alert(1)>")]
    [InlineData("<p onclick=\"alert(1)\" style=\"background:url(javascript:alert(1))\" class=\"x\" id=\"y\">a</p>")]
    [InlineData("<a href=\"javascript:alert(1)\">a</a>")]
    [InlineData("<a href=\" JaVaScRiPt:alert(1)\">a</a>")]
    [InlineData("<a href=\"jav&#x09;ascript:alert(1)\">a</a>")]
    [InlineData("<a href=\"&#106;avascript:alert(1)\">a</a>")]
    [InlineData("<a href=\"data:text/html;base64,PHNjcmlwdD5hbGVydCgxKTwvc2NyaXB0Pg==\">a</a>")]
    [InlineData("<svg><script>alert(1)</script></svg>")]
    [InlineData("<svg onload=alert(1)><p>a</p></svg>")]
    [InlineData("<iframe src=\"https://evil.example\"></iframe><p>a</p>")]
    [InlineData("<noscript><p title=\"</noscript><img src=x onerror=alert(1)>\"></noscript>")]
    [InlineData("<math><mtext><table><mglyph><style><img src=x onerror=alert(1)></style></mglyph></table></mtext></math>")]
    [InlineData("<form action=//evil.example><input name=a><button>go</button></form>")]
    [InlineData("<meta http-equiv=\"refresh\" content=\"0;url=//evil.example\"><base href=\"//evil.example/\"><p>a</p>")]
    [InlineData("</div></article></main></body></html><script>alert(1)</script>")]
    [InlineData("<p>a</p><template><script>alert(1)</script></template>")]
    [InlineData("<!--><script>alert(1)</script>--><p>a</p>")]
    [InlineData("<p>a<style>body{display:none}</style></p>")]
    public void FormattedTextCannotInjectAnything(string attack)
    {
        var document = new
        {
            schemaId = "post.news",
            content = new { headline = "T", body = attack, articleBody = attack, custom = attack },
            children = new[] { new { nodeId = "n1", schemaId = "block.paragraph", content = new { text = attack }, children = Array.Empty<object>() } }
        };

        ShouldBeHarmless(Render(document, body: attack));
        ShouldBeHarmless(Render(document, body: attack, amp: true), amp: true);
    }

    [Theory]
    [InlineData("\"><script>alert(1)</script>")]
    [InlineData("</title><script>alert(1)</script>")]
    [InlineData("' onmouseover='alert(1)")]
    [InlineData("<img src=x onerror=alert(1)>")]
    public void EveryPlainValueIsEncoded(string attack)
    {
        var document = new
        {
            schemaId = "post.news",
            content = new { headline = attack, description = attack },
            children = new object[]
            {
                new { schemaId = "block.heading", content = new { text = attack } },
                new { schemaId = "block.text", content = new { text = attack } },
                new { schemaId = "block.quote", content = new { text = attack, saidBy = attack, source = attack } }
            }
        };

        var html = Render(document, title: attack);

        ShouldBeHarmless(html);
        var page = new HtmlParser().ParseDocument(html);
        page.Title.ShouldBe(attack.Trim());
        page.QuerySelector("h1")!.TextContent.ShouldBe(attack);
        page.QuerySelector("h2")!.TextContent.ShouldBe(attack);
        page.QuerySelector("meta[name=description]")!.GetAttribute("content").ShouldBe(attack);
    }

    [Fact]
    public void FormattedTextKeepsItsStructureAndSafeLinks()
    {
        var html = Render(new
        {
            schemaId = "post.news",
            content = new
            {
                articleBody = "<h1>Big</h1><p dir=\"rtl\">One <strong>two</strong> <a href=\"https://example.org/a\" title=\"t\">three</a></p><ul><li>four</li></ul>"
            }
        });

        html.ShouldContain("<p dir=\"rtl\">One <strong>two</strong> <a href=\"https://example.org/a\" title=\"t\">three</a></p>");
        html.ShouldContain("<ul><li>four</li></ul>");
        // The page has one first-level heading: a body's own is unwrapped, its words kept.
        html.ShouldContain("Big");
        new HtmlParser().ParseDocument(html).QuerySelectorAll("h1").Length.ShouldBe(1);
    }

    [Fact]
    public void TheHeadingIsTheServedDocumentsHeadlineElseThePostsTitle()
    {
        // As Content serves a translation: the values translated, the post's title not.
        var translated = Render(new { schemaId = "post.news", content = new { headline = "عنوان مترجم" } }, title: "Own title");
        var page = new HtmlParser().ParseDocument(translated);
        page.Title.ShouldBe("عنوان مترجم");
        page.QuerySelector("h1")!.TextContent.ShouldBe("عنوان مترجم");
        translated.ShouldNotContain("Own title");

        Render(new { schemaId = "legacy.basic", content = new { title = "من الوثيقة" } }, title: "Own").ShouldContain("<h1>من الوثيقة</h1>");
        Render(new { schemaId = "x", content = new { } }, title: "Own").ShouldContain("<h1>Own</h1>");
    }

    [Fact]
    public void PlainTextKeepsItsParagraphsAndItsSigns()
    {
        var html = Render(new { schemaId = "legacy.basic", content = new { title = "T", body = "1 < 2 and 3 > 2\r\nsame\r\n\r\nnext" } });

        html.ShouldContain("<p>1 &lt; 2 and 3 &gt; 2<br>same</p><p>next</p>");
    }

    [Fact]
    public void ThePlainBodyBesideTheDocumentIsShownOnce()
    {
        Render(new { schemaId = "post.news", content = new { headline = "T" } }, body: "Beside").ShouldContain("<p>Beside</p>");

        var html = Render(new { schemaId = "legacy.basic", content = new { title = "T", body = "Inside" } }, body: "Inside");
        html.Split("Inside").Length.ShouldBe(2);
    }

    [Fact]
    public void ValuesThatAreNotSurelyTextAreLeftOut()
    {
        var html = Render(new
        {
            schemaId = "post.news",
            content = new { headline = "T", author = "user-8d1f", image = "3b0e6f0a-file-id", section = "unit-12", priority = "high", count = 4 },
            children = new object[]
            {
                new { schemaId = "block.image", content = new { image = "file-77", alt = "An alt", caption = "A caption" } },
                new
                {
                    schemaId = "block.custom", content = new { editor = "user-9" },
                    children = new object[] { new { schemaId = "block.paragraph", content = new { text = "<p>Nested</p>" } } }
                }
            }
        });

        foreach (var hidden in new[] { "user-8d1f", "3b0e6f0a-file-id", "unit-12", "high", "file-77", "user-9", "An alt" })
            html.ShouldNotContain(hidden);
        html.ShouldContain("<p>Nested</p>");
    }

    [Fact]
    public void ADeepOrOddDocumentDoesNoHarm()
    {
        object node = new { schemaId = "block.text", content = new { text = "deepest" } };
        for (var i = 0; i < 20; i++) node = new { schemaId = "block.x", content = new { }, children = new[] { node } };

        Render(new { schemaId = "x", content = "not an object", children = new[] { node } }).ShouldNotContain("deepest");
        Render(new { }).ShouldContain("<h1>T</h1>");
    }

    [Theory]
    [InlineData(null, "A headline", "en", "en")]
    [InlineData(null, "عنوان", "en", "ar")]
    [InlineData(null, "عنوان", "fa", "fa")]
    [InlineData(null, "Titre", "fr", "fr")]
    [InlineData(null, "Title", "ar", "en")]
    [InlineData("ar-EG", "A headline", "en", "ar-EG")]
    public void ThePagesLanguageIsTheTranslationElseFitsTheScript(string? served, string title, string fallback, string expected) =>
        SiteText.CultureOf(served, title, fallback).ShouldBe(expected);
}
