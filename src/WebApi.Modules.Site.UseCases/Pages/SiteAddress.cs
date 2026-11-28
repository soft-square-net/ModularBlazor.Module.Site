using System.Text.RegularExpressions;

namespace soft.square.net.WebApi.Modules.Site.UseCases.Pages;

/// <summary>The rules of public addresses. Paths are site-root paths, decoded unless a method says otherwise.</summary>
public static partial class SiteAddress
{
    public const int MaxPathLength = 1024;

    /// <summary>The first segment of the AMP addresses, <c>/amp/{publicId}/{slug}</c>.</summary>
    public const string Amp = "amp";

    /// <summary>A language tag such as ar, en-GB or zh-Hant-TW.</summary>
    public static bool IsCulture(string? tag) => tag is { Length: <= 35 } && CultureTag().IsMatch(tag);

    public static bool IsPublicId(string id) => PublicIdText().IsMatch(id) && id is not ("." or "..");

    /// <summary>
    /// The segments of a request path (without its leading slash), or null when it cannot be an address: too long, an
    /// empty, "." or ".." segment, or a control character.
    /// </summary>
    public static string[]? Segments(string path)
    {
        if (path.Length > MaxPathLength || path.Any(char.IsControl)) return null;
        var segments = path.Split('/');
        return segments.Any(s => s is "" or "." or "..") ? null : segments;
    }

    /// <summary>A path as it goes into a link, a header or a sitemap: every segment percent-encoded.</summary>
    public static string Encode(string path) => string.Join('/', path.Split('/').Select(Uri.EscapeDataString));

    /// <summary>
    /// True for a path of this site that is safe to redirect or link to: it starts with one slash (never another host),
    /// and has no backslash, control character, or "." / ".." segment.
    /// </summary>
    public static bool IsSitePath(string? path) =>
        path is { Length: > 1 } && path[0] == '/' && !path.Contains('\\') && Segments(path[1..]) is not null;

    /// <summary>The last segment of a path: the slug of a post's address.</summary>
    public static string LastSegment(string path) => path[(path.LastIndexOf('/') + 1)..];

    /// <summary>The AMP address of a post in the language <paramref name="canonicalPath"/> is of, encoded.</summary>
    public static string AmpPath(string publicId, string canonicalPath) =>
        $"/{Amp}/{Uri.EscapeDataString(publicId)}/{Uri.EscapeDataString(LastSegment(canonicalPath))}";

    /// <summary><c>?lang=</c> for a link, or nothing.</summary>
    public static string Query(string? lang) => lang is null ? "" : "?lang=" + Uri.EscapeDataString(lang);

    [GeneratedRegex("^[A-Za-z]{2,3}(-[A-Za-z0-9]{1,8}){0,3}\\z")]
    private static partial Regex CultureTag();

    [GeneratedRegex("^[A-Za-z0-9_.-]{1,64}\\z")]
    private static partial Regex PublicIdText();
}
