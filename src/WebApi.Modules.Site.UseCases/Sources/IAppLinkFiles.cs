namespace soft.square.net.WebApi.Modules.Site.UseCases.Sources;

/// <summary>An app-link file as the Readers service answered it.</summary>
public sealed record AppLinkFile(int Status, string? ContentType, string Body, string? CacheControl);

/// <summary>
/// The files that open a site's links in its apps, from the Readers service: <c>GET {ReadersApiUrl}/.well-known/{file}</c>
/// with the site's host in <c>X-Readers-Site</c>. Throws <see cref="SiteSourceException"/> when it cannot answer.
/// </summary>
public interface IAppLinkFiles
{
    /// <summary>The file, or null when no Readers service is configured.</summary>
    Task<AppLinkFile?> GetAsync(string host, string file, CancellationToken ct);
}
