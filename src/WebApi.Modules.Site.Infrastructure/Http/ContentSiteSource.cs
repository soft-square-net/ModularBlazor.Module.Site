using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Site.UseCases;
using soft.square.net.WebApi.Modules.Site.UseCases.Formats;
using soft.square.net.WebApi.Modules.Site.UseCases.Pages;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;

namespace soft.square.net.WebApi.Modules.Site.Infrastructure.Http;

/// <summary>
/// The module's one HTTP client (a singleton, disposed on unload). It carries no identity: no token, no cookie, nothing
/// of the reader's request. It follows no redirect.
/// </summary>
public sealed class SiteHttpClient : IDisposable
{
    public const long MaxResponseBytes = 8 * 1024 * 1024;

    public SiteHttpClient(IOptions<SiteOptions> options) : this(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        AutomaticDecompression = DecompressionMethods.All,
        PooledConnectionLifetime = TimeSpan.FromMinutes(2)
    }, TimeSpan.FromSeconds(Math.Clamp(options.Value.RequestTimeoutSeconds, 1, 100)))
    {
    }

    public SiteHttpClient(HttpMessageHandler handler, TimeSpan timeout) =>
        Client = new HttpClient(handler) { Timeout = timeout, MaxResponseContentBufferSize = MaxResponseBytes };

    public HttpClient Client { get; }

    /// <summary>
    /// GET <paramref name="url"/> (relative to <see cref="SiteOptions.ApiBaseUrl"/>, the gateway) for the tenant, the whole
    /// answer read within the client's timeout. Throws <see cref="SiteSourceException"/> when it cannot be sent or read.
    /// </summary>
    public Task<HttpResponseMessage> SendAsync(SiteOptions options, string tenant, string service, string url, CancellationToken ct) =>
        SendAsync(options, tenant, service, HttpMethod.Get, url, null, null, ct);

    /// <summary>
    /// <see cref="SendAsync(SiteOptions, string, string, string, CancellationToken)"/> with a method, extra request headers and a
    /// JSON body: for the calls the reader's page makes through the site (header-bidding floors and analytics).
    /// </summary>
    public async Task<HttpResponseMessage> SendAsync(SiteOptions options, string tenant, string service, HttpMethod method, string url,
        IReadOnlyDictionary<string, string>? headers, byte[]? jsonBody, CancellationToken ct)
    {
        if (!Uri.TryCreate(options.ApiBaseUrl.TrimEnd('/') + "/", UriKind.Absolute, out var baseUrl)
            || baseUrl.Scheme is not ("http" or "https"))
            throw new SiteSourceException("Site:ApiBaseUrl is not set: give the Site module the gateway's address on the Host Modules page.");
        var request = new HttpRequestMessage(method, new Uri(baseUrl, url));
        request.Headers.Add(TenancyNames.Header, tenant);
        if (headers is not null)
            foreach (var (name, value) in headers) request.Headers.TryAddWithoutValidation(name, value);
        if (jsonBody is not null)
        {
            request.Content = new ByteArrayContent(jsonBody);
            request.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
        }
        try
        {
            return await Client.SendAsync(request, HttpCompletionOption.ResponseContentRead, ct);
        }
        catch (Exception e) when (e is HttpRequestException || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            throw new SiteSourceException($"{service} could not be reached.", e);
        }
    }

    public void Dispose() => Client.Dispose();
}

/// <summary>
/// <see cref="ISiteSource"/> over the anonymous HTTP APIs of Content (<c>/api/content/public</c>) and ContentDesigner
/// (<c>/api/contentdesigner/render</c>), through the gateway, with the tenant in <c>X-Tenant</c> (scoped). The wire types
/// hold only the fields the site reads; no package of either module's server is referenced.
/// </summary>
public sealed class ContentSiteSource(SiteHttpClient http, ITenantContext tenant, IOptionsMonitor<SiteOptions> options) : ISiteSource, ISitePreviewSource
{
    private const string Content = "Content";
    private const string Designer = "ContentDesigner";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed record PostWire(string? PublicId, string? Title, DateTimeOffset PublishedAt, JsonElement Document,
        List<string>? Languages, List<string>? ServedLanguages, string? UrlPrefix, string? CanonicalPath, string? Body,
        string? Language = null, string? OriginalLanguage = null, List<AddressWire>? Addresses = null, string? CategoryId = null,
        List<AuthorWire>? Authors = null, List<ConceptWire>? Concepts = null, int? CategoryTermId = null, DateTimeOffset? CorrectedAt = null);

    private sealed record ConceptWire(string? Slug, List<ConceptNamesWire>? Labels, List<string>? SameAs, List<string>? From);

    private sealed record ConceptNamesWire(string? Language, string? Name, List<string>? Alternates);

    private sealed record AuthorWire(string? Name, string? Slug);

    private sealed record ResolvedWire(string? Status, string? PublicId, string? Location, PostWire? Post, string? Language = null, string? GoneReason = null);

    private sealed record AddressWire(string? Culture, string? Path);

    private sealed record SubjectWire(string? Id, string? Name, string? Slug, string? Description, string? Type, List<string>? SameAs,
        string? Image = null, List<LinkWire>? Links = null);
    private sealed record LinkWire(string? Label, string? Url);

    private sealed record ListItemWire(string? PublicId, string? Title, string? Summary, DateTimeOffset FirstPublishedAt, string? Path,
        string? Html, ImageWire? LeadImage = null);

    private sealed record ImageWire(string? Url, ImageFileWire? Image);

    private sealed record ImageFileWire(List<CropWire>? Crops);

    private sealed record CropWire(string? Name, List<SizeWire>? Sizes);

    private sealed record SizeWire(int Width, int Height);

    /// <summary>The lead picture; null for none, or one whose address is not a web address or a path of the site.</summary>
    private static SiteImage? ImageOf(ImageWire? wire) =>
        wire?.Url is { Length: > 0 } url && (IsWebAddress(url) || (url.StartsWith('/') && !url.StartsWith("//", StringComparison.Ordinal)))
            ? new SiteImage(url, (wire.Image?.Crops ?? []).Where(c => c is { Name.Length: > 0, Sizes.Count: > 0 }).DistinctBy(c => c.Name)
                .ToDictionary(c => c.Name!, c => (IReadOnlyList<(int, int)>)[.. c.Sizes!.Where(s => s is { Width: > 0, Height: > 0 }).Select(s => (s.Width, s.Height))]))
            : null;

    private sealed record ListWire(int Page, int PageSize, int Total, SubjectWire? Term, SubjectWire? Concept, List<ListItemWire>? Items, SubjectWire? Author = null);

    private sealed record KindWire(string? Key, string? UrlPrefix, Dictionary<string, string?>? Names);

    private sealed record ItemWire(string? PublicId, List<AddressWire>? Addresses, DateTimeOffset UpdatedAt);

    private sealed record PageWire(int Total, List<ItemWire>? Items);

    /// <summary>
    /// <c>GET /public/resolve?prefix=&amp;slug=</c>: the prefix is everything before the slug, the language folder and a
    /// news date included (<c>en/news/2026/12/04</c>). <c>culture</c> is the old <c>?lang=</c>, which Content answers with a
    /// move to that language's address.
    /// </summary>
    public async Task<SiteResolution> ResolveAsync(string path, string? culture, CancellationToken ct)
    {
        // Content asks for the two parts: the slug is the last segment, the prefix all before it.
        var address = path.TrimStart('/');
        var slash = address.LastIndexOf('/');
        if (slash <= 0) return SiteResolution.NotFound;
        var url = $"api/content/public/resolve?prefix={Uri.EscapeDataString(address[..slash])}&slug={Uri.EscapeDataString(address[(slash + 1)..])}"
                  + (culture is null ? "" : "&culture=" + Uri.EscapeDataString(culture));

        if (await ReadAsync<ResolvedWire>(Content, url, ct) is not { } answer) return SiteResolution.NotFound;
        if (answer.PublicId is not { Length: > 0 } publicId) throw Unexpected(Content, "an address without a public id");
        return answer.Status switch
        {
            "found" when answer.Post is not null => new SiteResolution(SiteAddressStatus.Found, publicId,
                Culture: answer.Language ?? answer.Post.Language ?? culture, Post: Post(answer.Post)),
            "moved" when answer.Location is not null => new SiteResolution(SiteAddressStatus.Moved, publicId, answer.Location),
            "gone" => new SiteResolution(SiteAddressStatus.Gone, publicId) { GoneReason = answer.GoneReason },
            _ => throw Unexpected(Content, $"the address status '{answer.Status}'")
        };
    }

    public async Task<SitePost?> GetPostAsync(string publicId, string? culture, CancellationToken ct)
    {
        if (!SiteAddress.IsPublicId(publicId)) return null;
        var url = $"api/content/public/{Uri.EscapeDataString(publicId)}" + (culture is null ? "" : "?culture=" + Uri.EscapeDataString(culture));
        return await ReadAsync<PostWire>(Content, url, ct) is { } post ? Post(post) : null;
    }

    public async Task<SiteDesignPage?> GetViewAsync(string publicId, string culture, SiteView view, CancellationToken ct)
    {
        if (!SiteAddress.IsPublicId(publicId)) return null;
        var url = $"api/contentdesigner/render/{Uri.EscapeDataString(publicId)}{(view == SiteView.Amp ? "/amp" : "")}?culture={Uri.EscapeDataString(culture)}"
                  + view switch { SiteView.Mobile => "&view=mobile", SiteView.Tablet => "&view=tablet", SiteView.Desktop => "&view=desktop", _ => "" };
        using var response = await SendAsync(Designer, url, ct);
        // No published design for the post, or no ContentDesigner at all (nothing is mapped at the route: a 404, or the
        // platform's 401 for an unmapped /api route; ContentDesigner's render itself is anonymous).
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Unauthorized) return null;
        if (response.StatusCode != HttpStatusCode.OK) throw Failure(Designer, response);
        if (response.Content.Headers.ContentType?.MediaType is not "text/html") throw Unexpected(Designer, "something that is not an HTML page");
        var html = await response.Content.ReadAsStringAsync(ct);
        if (html.Length == 0) throw Unexpected(Designer, "an empty page");
        // "responsive" (or no header, an older renderer): one page for every device. Anything else: a page for each view.
        var outputs = response.Headers.TryGetValues("X-Design-Outputs", out var values) ? string.Join(',', values).Trim() : "";
        return new SiteDesignPage(html, outputs.Length > 0 && !outputs.Equals("responsive", StringComparison.OrdinalIgnoreCase));
    }

    public async Task<string?> GetPreviewAsync(string token, CancellationToken ct)
    {
        if (!ISitePreviewSource.Looks(token)) return null;
        using var response = await SendAsync(Content, $"api/content/preview/{token}", ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        if (response.StatusCode != HttpStatusCode.OK) throw Failure(Content, response);
        if (response.Content.Headers.ContentType?.MediaType is not "text/html") throw Unexpected(Content, "something that is not an HTML page");
        return await response.Content.ReadAsStringAsync(ct);
    }

    /// <summary>
    /// Content's public render in a display. Content renders any key: a kind without that display gets its starter display
    /// of the key, else the starter layout. Only a page whose root was rendered with the key asked is the format; anything
    /// else is "no such format" (null).
    /// </summary>
    public async Task<string?> GetFormatAsync(string publicId, string culture, string format, CancellationToken ct)
    {
        if (!SiteAddress.IsPublicId(publicId)) return null;
        var url = $"api/content/public/{Uri.EscapeDataString(publicId)}/render?display={Uri.EscapeDataString(format)}&culture={Uri.EscapeDataString(culture)}";
        using var response = await SendAsync(Content, url, ct);
        if (response.StatusCode == HttpStatusCode.NotFound
            && response.Content.Headers.ContentType?.MediaType == "application/problem+json") return null;
        if (response.StatusCode != HttpStatusCode.OK) throw Failure(Content, response);
        if (response.Content.Headers.ContentType?.MediaType is not "text/html") throw Unexpected(Content, "something that is not an HTML page");
        var html = await response.Content.ReadAsStringAsync(ct);
        return FormatScript.DisplayOf(html) == format ? html : null;
    }

    public async Task<SiteListPage> ListPublishedAsync(int page, int pageSize, CancellationToken ct)
    {
        var list = await ReadAsync<PageWire>(Content, $"api/content/public?page={page}&pageSize={pageSize}", ct)
                   ?? throw Unexpected(Content, "'not found' for the list of published posts");
        return new SiteListPage(list.Total,
            [.. (list.Items ?? []).Select(i => new SiteListItem(i.PublicId ?? "",
                [.. (i.Addresses ?? []).Where(a => a.Path is not null).Select(a => new SiteLink(a.Culture, a.Path!))], i.UpdatedAt))]);
    }

    /// <summary>
    /// <c>GET /public/lists/{language}[/terms/{subject}|/concepts/{subject}|/authors/{subject}]</c>, or <c>?kind={subject}</c> for a
    /// post kind's list; null for Content's "no such term or concept" (its problem document).
    /// </summary>
    public async Task<SiteList?> ListAsync(SiteListQuery query, CancellationToken ct)
    {
        var url = $"api/content/public/lists/{Uri.EscapeDataString(query.Language)}" + query.Kind switch
        {
            SiteListKind.Term => "/terms/" + Uri.EscapeDataString(query.Subject ?? ""),
            SiteListKind.Concept => "/concepts/" + Uri.EscapeDataString(query.Subject ?? ""),
            SiteListKind.Author => "/authors/" + Uri.EscapeDataString(query.Subject ?? ""),
            _ => ""
        } + $"?page={query.Page}&pageSize={query.PageSize}"
          + (query.Kind == SiteListKind.PostKind ? "&kind=" + Uri.EscapeDataString(query.Subject ?? "") : "")
          + (query.Display is { Length: > 0 } display ? $"&display={Uri.EscapeDataString(display)}&heading={query.Heading}" : "");
        if (await ReadAsync<ListWire>(Content, url, ct) is not { } list) return null;
        var wire = query.Kind switch { SiteListKind.Concept => list.Concept, SiteListKind.Author => list.Author, _ => list.Term };
        var subject = wire is { Id.Length: > 0, Name.Length: > 0, Slug.Length: > 0 } s
            ? new SiteSubject(s.Id!, s.Name!, s.Slug!, s.Description, s.Type, s.SameAs, s.Image,
                s.Links?.Where(l => l.Label is { Length: > 0 } && IsWebAddress(l.Url)).Select(l => new SiteProfileLink(l.Label!, l.Url!)).ToList())
            : null;
        return new SiteList(query.Language, list.Page, list.PageSize, list.Total,
            query.Kind is SiteListKind.All or SiteListKind.PostKind ? null : subject,
            [.. (list.Items ?? []).Where(i => i.PublicId is { Length: > 0 } && i.Title is not null && SiteAddress.IsSitePath(i.Path))
                .Select(i => new SiteListEntry(i.PublicId!, i.Title!, i.Summary, i.Path!, i.FirstPublishedAt, i.Html, ImageOf(i.LeadImage)))]);
    }

    /// <summary>
    /// <c>GET /public/kinds</c>. Any 404 is an older Content without it (the address falls to its post route, or to
    /// nothing): no kind has a list page, and the site is as before.
    /// </summary>
    public async Task<IReadOnlyList<SitePostKind>> ListKindsAsync(CancellationToken ct)
    {
        using var response = await SendAsync(Content, "api/content/public/kinds", ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return [];
        if (response.StatusCode != HttpStatusCode.OK) throw Failure(Content, response);
        List<KindWire>? kinds;
        try { kinds = JsonSerializer.Deserialize<List<KindWire>>(await response.Content.ReadAsByteArrayAsync(ct), Json); }
        catch (JsonException e) { throw new SiteSourceException($"{Content} answered something that is not the expected JSON.", e); }
        return [.. (kinds ?? throw Unexpected(Content, "nothing"))
            .Select(k => (k.Key, Prefix: k.UrlPrefix?.Trim('/'), k.Names))
            .Where(k => k.Key is { Length: > 0 } && k.Prefix is { Length: > 0 } && SiteAddress.Segments(k.Prefix) is not null)
            .Select(k => new SitePostKind(k.Key!, k.Prefix!,
                (k.Names ?? []).Where(n => n.Value is { Length: > 0 }).ToDictionary(n => n.Key, n => n.Value!)))];
    }

    private static bool IsWebAddress(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp);

    private SitePost Post(PostWire post)
    {
        if (post.PublicId is not { Length: > 0 } publicId || post.Title is null || post.Document.ValueKind != JsonValueKind.Object)
            throw Unexpected(Content, "a post without its id, title or document");
        return new SitePost(publicId, post.Title, post.PublishedAt, post.Document.Clone(),
            post.Language is { Length: > 0 } language ? language : post.ServedLanguages is [var served, ..] ? served : null,
            post.UrlPrefix, post.CanonicalPath, post.Languages ?? [], post.Body)
        {
            OriginalLanguage = post.OriginalLanguage is { Length: > 0 } original ? original : null,
            Addresses = [.. (post.Addresses ?? []).Where(a => a.Path is not null).Select(a => new SiteLink(a.Culture, a.Path!))],
            CategoryId = post.CategoryId,
            CorrectedAt = post.CorrectedAt,
            CategoryTerm = post.CategoryTermId?.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Authors = [.. (post.Authors ?? []).Where(a => !string.IsNullOrWhiteSpace(a.Name))
                .Select(a => new SiteAuthor(a.Name!.Trim(), a.Slug is { Length: > 0 } slug ? slug : null))],
            Concepts = [.. (post.Concepts ?? []).Where(c => c.Slug is { Length: > 0 }).Select(c => new SiteConcept(c.Slug!,
                [.. (c.Labels ?? []).Where(l => l.Language is { Length: > 0 } && !string.IsNullOrWhiteSpace(l.Name))
                    .Select(l => new SiteConceptNames(l.Language!, l.Name!.Trim(), l.Alternates ?? []))],
                [.. (c.SameAs ?? []).Where(IsWebAddress)], c.From ?? []))]
        };
    }

    /// <summary>
    /// The JSON answer, or null for the API's own "not found": a problem document. A 404 without one means nothing is
    /// mapped at the route (the module is not installed or not active), which is not an answer about the address.
    /// </summary>
    private async Task<T?> ReadAsync<T>(string service, string url, CancellationToken ct) where T : class
    {
        using var response = await SendAsync(service, url, ct);
        if (response.StatusCode == HttpStatusCode.NotFound
            && response.Content.Headers.ContentType?.MediaType == "application/problem+json") return null;
        if (response.StatusCode != HttpStatusCode.OK) throw Failure(service, response);
        try
        {
            return JsonSerializer.Deserialize<T>(await response.Content.ReadAsByteArrayAsync(ct), Json)
                   ?? throw Unexpected(service, "nothing");
        }
        catch (JsonException e) { throw new SiteSourceException($"{service} answered something that is not the expected JSON.", e); }
    }

    private Task<HttpResponseMessage> SendAsync(string service, string url, CancellationToken ct) =>
        http.SendAsync(options.CurrentValue, tenant.Required.Id, service, url, ct);

    private static SiteSourceException Failure(string service, HttpResponseMessage response) =>
        new($"{service} answered {(int)response.StatusCode} for {response.RequestMessage?.RequestUri?.AbsolutePath}.");

    private static SiteSourceException Unexpected(string service, string what) => new($"{service} answered {what}.");
}
