using soft.square.net.WebApi.Modules.Site.UseCases.Pages;

namespace soft.square.net.WebApi.Modules.Site.UseCases.Seo;

/// <summary>
/// Module.Seo's manual redirects, by old address (kept in Site's cache). A <c>from</c> with a query matches only that query;
/// one without matches the path with any query. Paths are compared decoded and without a trailing <c>/</c>.
/// </summary>
public sealed class RedirectTable
{
    public static RedirectTable Empty { get; } = new([]);

    private readonly Dictionary<string, SeoRedirect> _byPath = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SeoRedirect> _byPathAndQuery = new(StringComparer.Ordinal);

    public RedirectTable(IEnumerable<SeoRedirect> redirects)
    {
        foreach (var redirect in redirects)
        {
            if (redirect.Status is not (301 or 302 or 410) || string.IsNullOrEmpty(redirect.From) || redirect.From[0] != '/') continue;
            if (redirect.Status != 410 && !IsTarget(redirect.To)) continue;
            var question = redirect.From.IndexOf('?');
            if (question < 0) _byPath.TryAdd(Trim(redirect.From), redirect);
            else _byPathAndQuery.TryAdd(Trim(redirect.From[..question]) + "?" + redirect.From[(question + 1)..], redirect);
            Size += redirect.From.Length + (redirect.To?.Length ?? 0) + 40;
        }
    }

    /// <summary>Its weight in the cache, in characters.</summary>
    public int Size { get; }

    public int Count => _byPath.Count + _byPathAndQuery.Count;

    /// <param name="path">The request's site path, decoded, with its leading <c>/</c>.</param>
    /// <param name="query">The request's query string without its <c>?</c>, as sent (decoded here); null or empty: none.</param>
    public SeoRedirect? Match(string path, string? query)
    {
        if (Count == 0) return null;
        var trimmed = Trim(path);
        if (!string.IsNullOrEmpty(query) && _byPathAndQuery.Count > 0
            && _byPathAndQuery.TryGetValue(trimmed + "?" + Decode(query), out var exact)) return exact;
        return _byPath.GetValueOrDefault(trimmed);
    }

    /// <summary>The <c>Location</c> of a redirect: an http(s) address as it is, a site path encoded.</summary>
    public static string Location(string to)
    {
        if (Uri.TryCreate(to, UriKind.Absolute, out var absolute) && absolute.Scheme is "http" or "https") return absolute.AbsoluteUri;
        var question = to.IndexOf('?');
        return question < 0
            ? SiteAddress.Encode(to)
            : SiteAddress.Encode(to[..question]) + "?" + EncodeQuery(to[(question + 1)..]);
    }

    private static bool IsTarget(string? to) =>
        to is { Length: > 0 }
        && (to == "/" || SiteAddress.IsSitePath(to.Split('?', 2)[0])
            || (Uri.TryCreate(to, UriKind.Absolute, out var absolute) && absolute.Scheme is "http" or "https"));

    /// <summary>Without a trailing slash; the root stays <c>/</c>.</summary>
    private static string Trim(string path) => path.Length > 1 ? path.TrimEnd('/') is { Length: > 0 } t ? t : "/" : path;

    private static string Decode(string query)
    {
        try { return Uri.UnescapeDataString(query.Replace('+', ' ')); }
        catch (UriFormatException) { return query; }
    }

    private static string EncodeQuery(string query) =>
        string.Join('&', query.Split('&').Select(pair => string.Join('=', pair.Split('=', 2).Select(Uri.EscapeDataString))));
}
