namespace soft.square.net.WebApi.Modules.Site.UseCases.Sources;

/// <summary>
/// Everything the public site reads, for the current tenant: only published data, read anonymously. Content (with
/// ContentDesigner's renderer) is the implementation today; a Readers implementation maps onto Readers' public API:
/// <list type="bullet">
/// <item><see cref="ResolveAsync"/>: <c>GET /v1/resolve?path=&amp;culture=</c> (200: Found with the id and culture; 301:
/// Moved with the Location; 410: Gone; 404: NotFound);</item>
/// <item><see cref="GetPostAsync"/>: <c>GET /v1/posts/{publicId}?culture=</c> (404: null);</item>
/// <item><see cref="GetViewAsync"/>: <c>GET /v1/posts/{publicId}/html|amp?culture=</c> (404: null, no such view);</item>
/// <item><see cref="ListPublishedAsync"/>: the entries of <c>GET /v1/sitemap.xml</c>, a page at a time;</item>
/// <item><see cref="ListAsync"/>: its lists by language, section and tag;</item>
/// <item><see cref="ListKindsAsync"/>: empty until Readers has lists by post kind.</item>
/// </list>
/// Every method throws <see cref="SiteSourceException"/> when it cannot answer.
/// </summary>
public interface ISiteSource
{
    /// <param name="path">A site-root path, decoded, such as <c>/news/some-slug</c> (the prefix may hold a slash). Matched exactly.</param>
    /// <param name="culture">The language the reader asked for, if any.</param>
    Task<SiteResolution> ResolveAsync(string path, string? culture, CancellationToken ct);

    /// <summary>The published post, or null when it is not published.</summary>
    Task<SitePost?> GetPostAsync(string publicId, string? culture, CancellationToken ct);

    /// <summary>
/// The post's designed page as a whole HTML document, or null when it has no published design. A device view
/// (<see cref="SiteView.Mobile"/> and on) is asked only when an earlier <see cref="SiteView.Page"/> answer said
/// <see cref="SiteDesignPage.PerView"/>; the source does not look at the reader.
/// </summary>
    Task<SiteDesignPage?> GetViewAsync(string publicId, string culture, SiteView view, CancellationToken ct);

    /// <summary>
    /// The post's page rendered in a format (a page display of its kind, <c>full-{name}</c>), as a whole HTML document;
    /// null when the post is not published or its kind has no such display. Content: <c>GET
    /// /api/content/public/{publicId}/render?display=&amp;culture=</c>; Readers (later): its <c>views.formats</c>.
    /// </summary>
    Task<string?> GetFormatAsync(string publicId, string culture, string format, CancellationToken ct);

    /// <summary>The published posts that have an address. <paramref name="page"/> starts at 1.</summary>
    Task<SiteListPage> ListPublishedAsync(int page, int pageSize, CancellationToken ct);

    /// <summary>
    /// A page of a public list (the home, section and tag pages); null when the list's term or concept does not exist.
    /// </summary>
    Task<SiteList?> ListAsync(SiteListQuery query, CancellationToken ct);

    /// <summary>The post kinds with a list page; none when the source has no such lists (an older Content).</summary>
    Task<IReadOnlyList<SitePostKind>> ListKindsAsync(CancellationToken ct);
}
