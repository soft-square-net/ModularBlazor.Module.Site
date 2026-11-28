using System.Text.Json;

namespace soft.square.net.WebApi.Modules.Site.UseCases.Sources;

/// <summary>What is at a public address.</summary>
public enum SiteAddressStatus
{
    /// <summary>A published post.</summary>
    Found,
    /// <summary>It moved for good: <see cref="SiteResolution.Location"/>.</summary>
    Moved,
    /// <summary>It was published here and is not any more.</summary>
    Gone,
    /// <summary>No post ever had the address.</summary>
    NotFound
}

/// <summary>
/// The answer for an address. <see cref="Post"/> is optional: a source that has the post at hand returns it (Content
/// does); one that does not (Readers' <c>resolve</c> answers ids only) leaves it null, and the site asks for it.
/// <see cref="Culture"/> is the language of the address, when the source knows it.
/// </summary>
public sealed record SiteResolution(SiteAddressStatus Status, string? PublicId = null, string? Location = null,
    string? Culture = null, SitePost? Post = null)
{
    public static SiteResolution NotFound { get; } = new(SiteAddressStatus.NotFound);
}

/// <summary>A published post in one language: only what readers may see.</summary>
/// <param name="Document">Content's published document in this language: <c>{ schemaId, content, children: [...] }</c>.</param>
/// <param name="Language">The translation the text came from; null: the post's own language, which the source does not name.</param>
/// <param name="UrlPrefix">The first part of the post's address; null for a post without one.</param>
/// <param name="CanonicalPath">The post's address in this language, <c>/{prefix}/{slug}</c>; null when it has none.</param>
/// <param name="Languages">The languages the post is translated into.</param>
/// <param name="Body">The published plain-text body, when the document does not hold it.</param>
public sealed record SitePost(string PublicId, string Title, DateTimeOffset PublishedAt, JsonElement Document,
    string? Language, string? UrlPrefix, string? CanonicalPath, IReadOnlyList<string> Languages,
    string? Body = null, string? Summary = null);

/// <summary>Which designed view of a post.</summary>
public enum SiteView
{
    Page,
    Amp
}

/// <summary>An address of a published post in one language (null: the post has one address for every language).</summary>
public sealed record SiteLink(string? Culture, string Path);

/// <summary>A published post in a sitemap.</summary>
public sealed record SiteListItem(string PublicId, IReadOnlyList<SiteLink> Addresses, DateTimeOffset UpdatedAt);

/// <summary>One page of the published posts, in a stable order.</summary>
public sealed record SiteListPage(int Total, IReadOnlyList<SiteListItem> Items);

/// <summary>
/// The source could not answer (it is down, refused, or answered something unexpected). It is never "not found" or "no
/// design": the site answers 503 and caches nothing.
/// </summary>
public sealed class SiteSourceException(string message, Exception? inner = null) : Exception(message, inner);
