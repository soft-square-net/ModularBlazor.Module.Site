namespace soft.square.net.WebApi.Modules.Site.UseCases.Sources;

/// <summary>A post's working copy by a preview link's secret (Content's <c>GET /api/content/preview/{secret}</c>). Never cached.</summary>
public interface ISitePreviewSource
{
    /// <summary>True for what a secret looks like: 48 lowercase hex characters. Anything else is not asked about.</summary>
    static bool Looks(string? token) => token is { Length: 48 } && token.All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f'));

    /// <summary>The whole HTML document, or null when the secret is unknown, ended or revoked.</summary>
    Task<string?> GetPreviewAsync(string token, CancellationToken ct);
}
