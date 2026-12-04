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

    public void Dispose() => Client.Dispose();
}

/// <summary>
/// <see cref="ISiteSource"/> over the anonymous HTTP APIs of Content (<c>/api/content/public</c>) and ContentDesigner
/// (<c>/api/contentdesigner/render</c>), through the gateway, with the tenant in <c>X-Tenant</c> (scoped). The wire types
/// hold only the fields the site reads; no package of either module's server is referenced.
/// </summary>
public sealed class ContentSiteSource(SiteHttpClient http, ITenantContext tenant, IOptionsMonitor<SiteOptions> options) : ISiteSource
{
    private const string Content = "Content";
    private const string Designer = "ContentDesigner";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed record PostWire(string? PublicId, string? Title, DateTimeOffset PublishedAt, JsonElement Document,
        List<string>? Languages, List<string>? ServedLanguages, string? UrlPrefix, string? CanonicalPath, string? Body);

    private sealed record ResolvedWire(string? Status, string? PublicId, string? Location, PostWire? Post);

    private sealed record AddressWire(string? Culture, string? Path);

    private sealed record ItemWire(string? PublicId, List<AddressWire>? Addresses, DateTimeOffset UpdatedAt);

    private sealed record PageWire(int Total, List<ItemWire>? Items);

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
            "found" when answer.Post is not null => new SiteResolution(SiteAddressStatus.Found, publicId, Culture: culture, Post: Post(answer.Post)),
            "moved" when answer.Location is not null => new SiteResolution(SiteAddressStatus.Moved, publicId, answer.Location),
            "gone" => new SiteResolution(SiteAddressStatus.Gone, publicId),
            _ => throw Unexpected(Content, $"the address status '{answer.Status}'")
        };
    }

    public async Task<SitePost?> GetPostAsync(string publicId, string? culture, CancellationToken ct)
    {
        if (!SiteAddress.IsPublicId(publicId)) return null;
        var url = $"api/content/public/{Uri.EscapeDataString(publicId)}" + (culture is null ? "" : "?culture=" + Uri.EscapeDataString(culture));
        return await ReadAsync<PostWire>(Content, url, ct) is { } post ? Post(post) : null;
    }

    public async Task<string?> GetViewAsync(string publicId, string culture, SiteView view, CancellationToken ct)
    {
        if (!SiteAddress.IsPublicId(publicId)) return null;
        var url = $"api/contentdesigner/render/{Uri.EscapeDataString(publicId)}{(view == SiteView.Amp ? "/amp" : "")}?culture={Uri.EscapeDataString(culture)}";
        using var response = await SendAsync(Designer, url, ct);
        // No published design for the post, or no ContentDesigner at all (nothing is mapped at the route).
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        if (response.StatusCode != HttpStatusCode.OK) throw Failure(Designer, response);
        if (response.Content.Headers.ContentType?.MediaType is not "text/html") throw Unexpected(Designer, "something that is not an HTML page");
        var html = await response.Content.ReadAsStringAsync(ct);
        return html.Length > 0 ? html : throw Unexpected(Designer, "an empty page");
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

    private SitePost Post(PostWire post)
    {
        if (post.PublicId is not { Length: > 0 } publicId || post.Title is null || post.Document.ValueKind != JsonValueKind.Object)
            throw Unexpected(Content, "a post without its id, title or document");
        return new SitePost(publicId, post.Title, post.PublishedAt, post.Document.Clone(),
            post.ServedLanguages is [var served, ..] ? served : null, post.UrlPrefix, post.CanonicalPath, post.Languages ?? [],
            post.Body);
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

    private async Task<HttpResponseMessage> SendAsync(string service, string url, CancellationToken ct)
    {
        if (!Uri.TryCreate(options.CurrentValue.ApiBaseUrl.TrimEnd('/') + "/", UriKind.Absolute, out var baseUrl)
            || baseUrl.Scheme is not ("http" or "https"))
            throw new SiteSourceException("Site:ApiBaseUrl is not set: give the Site module the gateway's address on the Host Modules page.");
        var request = new HttpRequestMessage(HttpMethod.Get, new Uri(baseUrl, url));
        request.Headers.Add(TenancyNames.Header, tenant.Required.Id);
        try
        {
            // Reads the whole answer, up to the client's limit, within its timeout.
            return await http.Client.SendAsync(request, HttpCompletionOption.ResponseContentRead, ct);
        }
        catch (Exception e) when (e is HttpRequestException || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            throw new SiteSourceException($"{service} could not be reached.", e);
        }
    }

    private static SiteSourceException Failure(string service, HttpResponseMessage response) =>
        new($"{service} answered {(int)response.StatusCode} for {response.RequestMessage?.RequestUri?.AbsolutePath}.");

    private static SiteSourceException Unexpected(string service, string what) => new($"{service} answered {what}.");
}
