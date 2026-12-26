using System.Net;
using System.Text;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Site.Infrastructure.Http;
using soft.square.net.WebApi.Modules.Site.UseCases;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;

namespace soft.square.net.WebApi.Modules.Site.IntegrationTests.Http;

public sealed class ContentSiteSourceTests
{
    private readonly FakeGateway _gateway = new();
    private readonly SiteOptions _options = new() { ApiBaseUrl = "http://gateway.test/" };
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ContentSiteSource Source() =>
        new(new SiteHttpClient(_gateway, TimeSpan.FromSeconds(5)), new TestTenant("acme"), new Monitor(_options));

    // Content's answer, with the fields the site does not read.
    private const string PostJson = """
        {"id":7,"publicId":"p1","permalink":"/api/content/public/p1","postKind":"post.news","pressId":"x","categoryId":"c",
         "title":"مرحبا","publishedAt":"2026-11-28T10:00:00+00:00","schemaId":"post.news","schemaVersion":1,
         "document":{"schemaId":"post.news","content":{"headline":"مرحبا"},"children":[]},
         "languages":["ar"],"servedLanguages":["ar"],"urlPrefix":"news/local","canonicalPath":"/news/local/مرحبا","body":""}
        """;

    [Fact]
    public async Task AnAddressIsAskedAsItsPrefixAndSlugAnonymouslyForTheTenant()
    {
        _gateway.Answer(HttpStatusCode.OK, $$"""{"status":"found","publicId":"p1","location":null,"post":{{PostJson}}}""");

        var answer = await Source().ResolveAsync("/news/local/مرحبا", "ar-EG", Ct);

        var request = _gateway.Requests.ShouldHaveSingleItem();
        request.RequestUri!.AbsoluteUri.ShouldBe(
            $"http://gateway.test/api/content/public/resolve?prefix=news%2Flocal&slug={Uri.EscapeDataString("مرحبا")}&culture=ar-EG");
        request.Headers.GetValues("X-Tenant").ShouldBe(["acme"]);
        request.Headers.Authorization.ShouldBeNull();
        request.Headers.Contains("Cookie").ShouldBeFalse();
        answer.Status.ShouldBe(SiteAddressStatus.Found);
        answer.Post!.Language.ShouldBe("ar");
        answer.Post.CanonicalPath.ShouldBe("/news/local/مرحبا");
        answer.Post.UrlPrefix.ShouldBe("news/local");
        answer.Post.Document.GetProperty("content").GetProperty("headline").GetString().ShouldBe("مرحبا");
    }

    [Theory]
    [InlineData("""{"status":"moved","publicId":"p1","location":"/news/new"}""", SiteAddressStatus.Moved, "/news/new")]
    [InlineData("""{"status":"gone","publicId":"p1"}""", SiteAddressStatus.Gone, null)]
    public async Task MovedAndGoneAreRead(string json, SiteAddressStatus status, string? location)
    {
        _gateway.Answer(HttpStatusCode.OK, json);

        var answer = await Source().ResolveAsync("/news/old", null, Ct);

        answer.Status.ShouldBe(status);
        answer.Location.ShouldBe(location);
    }

    [Fact]
    public async Task TheApisOwnNotFoundIsAnAnswer()
    {
        _gateway.Answer(HttpStatusCode.NotFound, """{"title":"Not found","status":404}""", "application/problem+json");

        (await Source().ResolveAsync("/news/x", null, Ct)).Status.ShouldBe(SiteAddressStatus.NotFound);
        (await Source().GetPostAsync("p1", null, Ct)).ShouldBeNull();
    }

    [Fact]
    public async Task ANotFoundWithoutAProblemMeansContentIsNotThere()
    {
        _gateway.Answer(HttpStatusCode.NotFound, "", null);

        await Should.ThrowAsync<SiteSourceException>(() => Source().ResolveAsync("/news/x", null, Ct));
        await Should.ThrowAsync<SiteSourceException>(() => Source().GetPostAsync("p1", null, Ct));
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Redirect)]
    public async Task AnyOtherAnswerIsAFailureNotAnAbsence(HttpStatusCode status)
    {
        _gateway.Answer(status, """{"title":"x"}""", "application/problem+json");

        await Should.ThrowAsync<SiteSourceException>(() => Source().ResolveAsync("/news/x", null, Ct));
        await Should.ThrowAsync<SiteSourceException>(() => Source().GetPostAsync("p1", null, Ct));
        // The renderer's route is anonymous: a 401 is the platform's answer when nothing is mapped there (no ContentDesigner).
        if (status == HttpStatusCode.Unauthorized) (await Source().GetViewAsync("p1", "en", SiteView.Page, Ct)).ShouldBeNull();
        else await Should.ThrowAsync<SiteSourceException>(() => Source().GetViewAsync("p1", "en", SiteView.Page, Ct));
        await Should.ThrowAsync<SiteSourceException>(() => Source().ListPublishedAsync(1, 500, Ct));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("""{"status":"found","publicId":"p1"}""")]
    [InlineData("""{"status":"other","publicId":"p1"}""")]
    [InlineData("""{"status":"gone"}""")]
    public async Task AnUnexpectedBodyIsAFailure(string json)
    {
        _gateway.Answer(HttpStatusCode.OK, json);

        await Should.ThrowAsync<SiteSourceException>(() => Source().ResolveAsync("/news/x", null, Ct));
    }

    [Theory]
    [InlineData(SiteView.Page, "http://gateway.test/api/contentdesigner/render/p1?culture=ar")]
    [InlineData(SiteView.Amp, "http://gateway.test/api/contentdesigner/render/p1/amp?culture=ar")]
    public async Task AViewComesFromTheRenderer(SiteView view, string url)
    {
        _gateway.Answer(HttpStatusCode.OK, "<!doctype html>x", "text/html");

        var page = (await Source().GetViewAsync("p1", "ar", view, Ct))!;
        page.Html.ShouldBe("<!doctype html>x");
        page.PerView.ShouldBeFalse();
        _gateway.Requests.ShouldHaveSingleItem().RequestUri!.AbsoluteUri.ShouldBe(url);
    }

    [Theory]
    [InlineData("responsive", false)]
    [InlineData("Responsive", false)]
    [InlineData("mobile,desktop", true)]
    [InlineData("mobile,tablet,desktop", true)]
    public async Task TheDesignsOutputsSayWhetherItHasAPageForEachView(string outputs, bool perView)
    {
        _gateway.Answer(HttpStatusCode.OK, "<!doctype html>x", "text/html");
        _gateway.Outputs = outputs;

        (await Source().GetViewAsync("p1", "ar", SiteView.Page, Ct))!.PerView.ShouldBe(perView);
    }

    [Theory]
    [InlineData(SiteView.Mobile, "mobile")]
    [InlineData(SiteView.Tablet, "tablet")]
    [InlineData(SiteView.Desktop, "desktop")]
    public async Task ADeviceViewIsAskedWithItsViewParameter(SiteView view, string name)
    {
        _gateway.Answer(HttpStatusCode.OK, "<!doctype html>x", "text/html");
        _gateway.Outputs = "mobile,desktop";

        await Source().GetViewAsync("p1", "ar", view, Ct);

        _gateway.Requests.ShouldHaveSingleItem().RequestUri!.AbsoluteUri
            .ShouldBe($"http://gateway.test/api/contentdesigner/render/p1?culture=ar&view={name}");
    }

    [Theory]
    [InlineData("application/problem+json")] // no published design
    [InlineData(null)] // no ContentDesigner
    public async Task TheRenderersNotFoundMeansNoDesign(string? contentType)
    {
        _gateway.Answer(HttpStatusCode.NotFound, "", contentType);

        (await Source().GetViewAsync("p1", "en", SiteView.Page, Ct)).ShouldBeNull();
    }

    [Theory]
    [InlineData("<!doctype html>", "application/json")]
    [InlineData("", "text/html")]
    public async Task ARendererAnswerThatIsNotAPageIsAFailure(string body, string contentType)
    {
        _gateway.Answer(HttpStatusCode.OK, body, contentType);

        await Should.ThrowAsync<SiteSourceException>(() => Source().GetViewAsync("p1", "en", SiteView.Page, Ct));
    }

    [Fact]
    public async Task ThePublishedListIsReadAPageAtATime()
    {
        _gateway.Answer(HttpStatusCode.OK, """
            {"page":2,"pageSize":500,"total":501,"items":[{"publicId":"p1","title":"T","addresses":[{"culture":"en","path":"/news/t"},{"path":"/news/p1"}],"updatedAt":"2026-11-28T10:00:00Z"}]}
            """);

        var page = await Source().ListPublishedAsync(2, 500, Ct);

        _gateway.Requests.ShouldHaveSingleItem().RequestUri!.PathAndQuery.ShouldBe("/api/content/public?page=2&pageSize=500");
        page.Total.ShouldBe(501);
        page.Items.ShouldHaveSingleItem().Addresses.ShouldBe([new SiteLink("en", "/news/t"), new SiteLink(null, "/news/p1")]);
    }

    [Theory]
    [InlineData("..")]
    [InlineData("a/b")]
    [InlineData("a?x=1")]
    [InlineData("")]
    public async Task AStrangePublicIdNeverReachesAnApi(string publicId)
    {
        (await Source().GetPostAsync(publicId, null, Ct)).ShouldBeNull();
        (await Source().GetViewAsync(publicId, "en", SiteView.Page, Ct)).ShouldBeNull();
        _gateway.Requests.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData("gateway")]
    [InlineData("file:///etc/")]
    public async Task WithoutTheGatewaysAddressNothingIsAsked(string baseUrl)
    {
        _options.ApiBaseUrl = baseUrl;

        var failure = await Should.ThrowAsync<SiteSourceException>(() => Source().ResolveAsync("/news/x", null, Ct));

        failure.Message.ShouldContain("Site:ApiBaseUrl");
        _gateway.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task AFoundPostCarriesItsLanguagesAddressesAndCategory()
    {
        _gateway.Answer(HttpStatusCode.OK, """
            {"status":"found","publicId":"p1","language":"ar","post":{"publicId":"p1","title":"مرحبا","publishedAt":"2026-11-28T10:00:00+00:00",
             "authors":[{"name":"منى علي","slug":"mona-ali"},{"name":"Desk","slug":null},{"name":" ","slug":"x"}],
             "concepts":[{"id":"8","slug":"alexandria","labels":[{"language":"ar","name":"الإسكندرية","alternates":["إسكندرية"]},{"language":"en","name":" ","alternates":[]}],
                          "sameAs":["https://www.wikidata.org/wiki/Q87","javascript:alert(1)"],"from":["keywords","about"]},{"id":"9","slug":""}],
             "categoryId":"press-12","categoryTermId":7,"document":{"schemaId":"post.news","content":{},"children":[]},"languages":["en"],"servedLanguages":["ar"],
             "urlPrefix":"news","canonicalPath":"/ar/news/مرحبا","language":"ar","originalLanguage":"en",
             "addresses":[{"culture":"en","path":"/en/news/hello"},{"culture":"ar","path":"/ar/news/مرحبا"}]}}
            """);

        var answer = await Source().ResolveAsync("/ar/news/مرحبا", null, Ct);

        _gateway.Requests[0].RequestUri!.Query.ShouldBe($"?prefix=ar%2Fnews&slug={Uri.EscapeDataString("مرحبا")}");
        answer.Culture.ShouldBe("ar");
        answer.Post!.Language.ShouldBe("ar");
        answer.Post.OriginalLanguage.ShouldBe("en");
        answer.Post.CategoryId.ShouldBe("press-12");
        answer.Post.CategoryTerm.ShouldBe("7");
        answer.Post.Authors.ShouldBe([new SiteAuthor("منى علي", "mona-ali"), new SiteAuthor("Desk", null)]);
        var concept = answer.Post.Concepts.ShouldHaveSingleItem();
        concept.Slug.ShouldBe("alexandria");
        var names = concept.Names.ShouldHaveSingleItem();
        (names.Language, names.Name).ShouldBe(("ar", "الإسكندرية"));
        names.Alternates.ShouldBe(["إسكندرية"]);
        concept.SameAs.ShouldBe(["https://www.wikidata.org/wiki/Q87"]);
        concept.Roles.ShouldBe(["keywords", "about"]);
        answer.Post.Addresses.ShouldBe([new SiteLink("en", "/en/news/hello"), new SiteLink("ar", "/ar/news/مرحبا")]);
    }

    [Fact]
    public async Task AnAuthorsListCarriesWhoTheyAreAndOnlyWebLinks()
    {
        _gateway.Answer(HttpStatusCode.OK, """
            {"language":"en","page":1,"pageSize":20,"total":0,"items":[],
             "author":{"id":"mona-ali","name":"Mona Ali","slug":"mona-ali","type":"Person","image":"https://api.example.com/mona.jpg",
                       "links":[{"label":"Website","url":"https://example.org/mona"},{"label":"Bad","url":"javascript:alert(1)"}]}}
            """);

        var list = await Source().ListAsync(new SiteListQuery("en", SiteListKind.Author, "mona-ali"), Ct);

        _gateway.Requests[0].RequestUri!.PathAndQuery.ShouldBe("/api/content/public/lists/en/authors/mona-ali?page=1&pageSize=20");
        list!.Subject!.Image.ShouldBe("https://api.example.com/mona.jpg");
        list.Subject.Links.ShouldBe([new SiteProfileLink("Website", "https://example.org/mona")]);
    }

    [Fact]
    public async Task AListIsReadWithItsDisplayAndSubject()
    {
        _gateway.Answer(HttpStatusCode.OK, """
            {"language":"en","page":2,"pageSize":20,"total":41,"display":"card",
             "concept":{"id":"kw-9","name":"Cairo Metro","slug":"cairo-metro","description":"d","nameLanguage":"en","type":"Place","sameAs":["https://www.wikidata.org/wiki/Q1"]},
             "items":[{"publicId":"p1","postKind":"post.news","title":"Line 4","summary":"s","firstPublishedAt":"2026-12-01T08:00:00Z",
                       "publishedAt":"2026-12-01T08:00:00Z","updatedAt":"2026-12-01T08:00:00Z","path":"/en/news/line-4","addresses":[],
                       "noIndex":false,"canonicalElsewhere":false,"html":"<article>x</article>"},
                      {"publicId":"p2","title":"bad","path":"//evil.example"}]}
            """);

        var list = await Source().ListAsync(new SiteListQuery("en", SiteListKind.Concept, "cairo-metro", 2, 20, "card", 2), Ct);

        _gateway.Requests[0].RequestUri!.PathAndQuery.ShouldBe("/api/content/public/lists/en/concepts/cairo-metro?page=2&pageSize=20&display=card&heading=2");
        list!.Pages.ShouldBe(3);
        list.Subject.ShouldBe(new SiteSubject("kw-9", "Cairo Metro", "cairo-metro", "d", "Place", list.Subject!.SameAs));
        list.Subject.SameAs.ShouldBe(["https://www.wikidata.org/wiki/Q1"]);
        var item = list.Items.ShouldHaveSingleItem(); // the one whose address is not the site's is left out
        item.Html.ShouldBe("<article>x</article>");
        item.Path.ShouldBe("/en/news/line-4");

        _gateway.Answer(HttpStatusCode.NotFound, """{"status":404}""", "application/problem+json");
        (await Source().ListAsync(new SiteListQuery("en", SiteListKind.Term, "nothing"), Ct)).ShouldBeNull();
        _gateway.Requests[^1].RequestUri!.PathAndQuery.ShouldBe("/api/content/public/lists/en/terms/nothing?page=1&pageSize=20");
    }

    [Fact]
    public async Task TheKindsWithAListPageAndAKindsListAreRead()
    {
        _gateway.Answer(HttpStatusCode.OK, """[{"key":"post.recipe","urlPrefix":"/recipes/","names":{"en":"Recipes"}},{"key":"post.x","urlPrefix":null}]""");

        var kind = (await Source().ListKindsAsync(Ct)).ShouldHaveSingleItem();

        kind.Key.ShouldBe("post.recipe");
        kind.UrlPrefix.ShouldBe("recipes");
        kind.NameIn("en").ShouldBe("Recipes");
        _gateway.Requests[0].RequestUri!.PathAndQuery.ShouldBe("/api/content/public/kinds");

        _gateway.Answer(HttpStatusCode.OK, """{"page":1,"pageSize":20,"total":0,"items":[]}""");
        var list = await Source().ListAsync(new SiteListQuery("en", SiteListKind.PostKind, "post.recipe"), Ct);
        list!.Subject.ShouldBeNull();
        _gateway.Requests[^1].RequestUri!.PathAndQuery.ShouldBe("/api/content/public/lists/en?page=1&pageSize=20&kind=post.recipe");
    }

    [Theory]
    [InlineData("""{"status":404}""", "application/problem+json")]
    [InlineData("", null)]
    public async Task AContentWithoutKindsHasNone(string body, string? type)
    {
        _gateway.Answer(HttpStatusCode.NotFound, body, type);

        (await Source().ListKindsAsync(Ct)).ShouldBeEmpty();

        _gateway.Answer(HttpStatusCode.InternalServerError, "");
        await Should.ThrowAsync<SiteSourceException>(() => Source().ListKindsAsync(Ct));
    }

    [Fact]
    public async Task AnUnreachableOrSlowGatewayIsAFailure()
    {
        _gateway.Failure = new HttpRequestException("refused");
        await Should.ThrowAsync<SiteSourceException>(() => Source().ResolveAsync("/news/x", null, Ct));

        _gateway.Failure = new TaskCanceledException("timeout");
        await Should.ThrowAsync<SiteSourceException>(() => Source().GetViewAsync("p1", "en", SiteView.Page, Ct));
    }

    internal sealed class FakeGateway : HttpMessageHandler
    {
        private (HttpStatusCode Status, string Body, string? ContentType, string? CacheControl) _answer = (HttpStatusCode.OK, "{}", "application/json", null);

        public List<HttpRequestMessage> Requests { get; } = [];
        public Exception? Failure { get; set; }

        /// <summary>The <c>X-Design-Outputs</c> of the answer; none when null.</summary>
        public string? Outputs { get; set; }

        public void Answer(HttpStatusCode status, string body, string? contentType = "application/json", string? cacheControl = null) =>
            _answer = (status, body, contentType, cacheControl);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request);
            if (Failure is not null) throw Failure;
            var content = new ByteArrayContent(Encoding.UTF8.GetBytes(_answer.Body));
            if (_answer.ContentType is not null) content.Headers.TryAddWithoutValidation("Content-Type", _answer.ContentType + "; charset=utf-8");
            var response = new HttpResponseMessage(_answer.Status) { Content = content, RequestMessage = request };
            if (Outputs is not null) response.Headers.TryAddWithoutValidation("X-Design-Outputs", Outputs);
            if (_answer.CacheControl is not null) response.Headers.TryAddWithoutValidation("Cache-Control", _answer.CacheControl);
            return Task.FromResult(response);
        }
    }

    internal sealed class TestTenant(string id) : ITenantContext
    {
        public TenantInfo? Tenant { get; } = new(id, id, TenantStatus.Active, [], "", "");
        public string? ResolvedBy => "test";
    }

    internal sealed class Monitor(SiteOptions value) : IOptionsMonitor<SiteOptions>
    {
        public SiteOptions CurrentValue => value;
        public SiteOptions Get(string? name) => value;
        public IDisposable? OnChange(Action<SiteOptions, string?> listener) => null;
    }
}
