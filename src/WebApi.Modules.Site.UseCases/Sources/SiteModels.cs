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

    /// <summary>Why a gone post is gone: <c>unpublished</c> or <c>takedown</c>; null when the source does not say.</summary>
    public string? GoneReason { get; init; }
}

/// <summary>A published post in one language: only what readers may see.</summary>
/// <param name="Document">Content's published document in this language: <c>{ schemaId, content, children: [...] }</c>.</param>
/// <param name="Language">The language of this page (Content's <c>language</c>: the served translation's, else the post's own);
/// null when the source does not name it.</param>
/// <param name="UrlPrefix">The kind's part of the post's address; null for a post without one.</param>
/// <param name="CanonicalPath">The post's address in this language, <c>/{language}/{prefix}/{slug}</c>; null when it has none.</param>
/// <param name="Languages">The languages the post is translated into.</param>
/// <param name="Body">The published plain-text body, when the document does not hold it.</param>
public sealed record SitePost(string PublicId, string Title, DateTimeOffset PublishedAt, JsonElement Document,
    string? Language, string? UrlPrefix, string? CanonicalPath, IReadOnlyList<string> Languages,
    string? Body = null, string? Summary = null)
{
    /// <summary>The language the post is written in; null when the source does not name it.</summary>
    public string? OriginalLanguage { get; init; }

    /// <summary>The post's address in each of its languages, its own language first (<c>hreflang</c>, the language switcher).</summary>
    public IReadOnlyList<SiteLink> Addresses { get; init; } = [];

    /// <summary>Content's category of the post (<c>{pressId}-{termId}</c>): its section, for the breadcrumbs.</summary>
    public string? CategoryId { get; init; }

    /// <summary>When the desk put the post out again after a correction; null when it was never corrected (or the source does not say).</summary>
    public DateTimeOffset? CorrectedAt { get; init; }

    /// <summary>The Taxonomies term of that category; null when the source does not say (then <see cref="CategoryId"/> is read for it).</summary>
    public string? CategoryTerm { get; init; }

    /// <summary>Who wrote it, as readers may see it; empty when the source does not say.</summary>
    public IReadOnlyList<SiteAuthor> Authors { get; init; } = [];

    /// <summary>The Keywords concepts it names, in its own order; empty when the source does not say.</summary>
    public IReadOnlyList<SiteConcept> Concepts { get; init; } = [];
}

/// <summary>
/// A concept a post names: its slug (the tag page), its names in each language, its <c>sameAs</c> addresses, and
/// <see cref="Roles"/>, where the post names it (<c>keywords</c>, <c>about</c>, <c>mentions</c>).
/// </summary>
public sealed record SiteConcept(string Slug, IReadOnlyList<SiteConceptNames> Names, IReadOnlyList<string> SameAs, IReadOnlyList<string> Roles);

/// <summary>A concept's name in one language and its other names there.</summary>
public sealed record SiteConceptNames(string Language, string Name, IReadOnlyList<string> Alternates);

/// <summary>An author of a post: their name, and the address of their page (<c>/{language}/authors/{Slug}</c>); null without one.</summary>
public sealed record SiteAuthor(string Name, string? Slug);

/// <summary>
/// Which designed view of a post. <see cref="Page"/> is the web page asked without a view: the responsive page, or the
/// base (mobile) page of a design with a page for each view. <see cref="Mobile"/>, <see cref="Tablet"/> and
/// <see cref="Desktop"/> are asked only of a design that has per-view outputs.
/// </summary>
public enum SiteView
{
    Page,
    Amp,
    Mobile,
    Tablet,
    Desktop
}

/// <summary>A designed page and whether the design has a page for each view (the renderer's <c>X-Design-Outputs</c> is not <c>responsive</c>).</summary>
public sealed record SiteDesignPage(string Html, bool PerView = false);

/// <summary>An address of a published post in one language (null: the post has one address for every language).</summary>
public sealed record SiteLink(string? Culture, string Path);

/// <summary>A published post in a sitemap.</summary>
public sealed record SiteListItem(string PublicId, IReadOnlyList<SiteLink> Addresses, DateTimeOffset UpdatedAt);

/// <summary>One page of the published posts, in a stable order.</summary>
public sealed record SiteListPage(int Total, IReadOnlyList<SiteListItem> Items);

/// <summary>Which posts a list holds: all of a language, those filed under a section term, or those naming a concept.</summary>
public enum SiteListKind
{
    All,
    Term,
    Concept,
    /// <summary>The posts of one published author (their page).</summary>
    Author,
    /// <summary>The posts of one post kind (content type) that has a list page.</summary>
    PostKind
}

/// <summary>A post kind with a public list page (Content: <c>GET /public/kinds</c>), at <c>/{language}/{UrlPrefix}</c>.</summary>
/// <param name="Key">The kind's key (<c>post.recipe</c>).</param>
/// <param name="UrlPrefix">Without surrounding slashes; it may hold one.</param>
/// <param name="Names">The kind's name by language.</param>
public sealed record SitePostKind(string Key, string UrlPrefix, IReadOnlyDictionary<string, string> Names)
{
    /// <summary>The name in the language, else the English one, else the key.</summary>
    public string NameIn(string language) => Find(language) ?? Find("en") ?? Key;

    private string? Find(string language) => Names
        .FirstOrDefault(n => n.Key.Equals(language, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(n.Value)).Value;
}

/// <summary>
/// A page of a public list (Content: <c>GET /public/lists/{language}[/terms/{subject}|/concepts/{subject}]</c>, or
/// <c>?kind={subject}</c>), newest first.
/// </summary>
/// <param name="Subject">The term's or concept's id or slug, the author's address, or the post kind's key; null for
/// <see cref="SiteListKind.All"/>.</param>
/// <param name="Display">The list display each item's HTML is rendered with (<c>card</c>, <c>teaser</c>, <c>list-item</c>); null: no HTML.</param>
/// <param name="Heading">The heading level of each item's title, 2 to 6.</param>
public sealed record SiteListQuery(string Language, SiteListKind Kind = SiteListKind.All, string? Subject = null, int Page = 1,
    int PageSize = 20, string? Display = null, int Heading = 2);

/// <summary>
/// The section term or concept a list is about, in the list's language. <see cref="Type"/> and <see cref="SameAs"/> are a
/// concept's (its schema.org type, links to Wikidata and Wikipedia).
/// </summary>
public sealed record SiteSubject(string Id, string Name, string Slug, string? Description = null, string? Type = null,
    IReadOnlyList<string>? SameAs = null, string? Image = null, IReadOnlyList<SiteProfileLink>? Links = null);

/// <summary>A link an author page shows.</summary>
public sealed record SiteProfileLink(string Label, string Url);

/// <summary>A post of a list: its address in the list's language and, when a display was asked, its HTML.</summary>
public sealed record SiteListEntry(string PublicId, string Title, string? Summary, string Path, DateTimeOffset PublishedAt,
    string? Html = null, SiteImage? Image = null);

/// <summary>A post's lead picture: its address and, per crop ("4:3"), the sizes Storage has it in.</summary>
public sealed partial record SiteImage(string Url, IReadOnlyDictionary<string, IReadOnlyList<(int Width, int Height)>>? Crops = null)
{
    /// <summary>The picture in a crop, at least <paramref name="width"/> wide when it can be; its own address when it has no such crop.</summary>
    public string At(string crop, int width)
    {
        var sizes = Of(crop);
        return sizes.Count == 0 ? Url : Sized(sizes.Where(s => s.Width >= width).DefaultIfEmpty(sizes[^1]).First());
    }

    public string? SrcSet(string crop) =>
        Of(crop) is { Count: > 1 } sizes ? string.Join(", ", sizes.Select(s => $"{Sized(s)} {s.Width}w")) : null;

    private IReadOnlyList<(int Width, int Height)> Of(string crop) =>
        Crops is not null && Crops.TryGetValue(crop, out var sizes) && Size().IsMatch(Url) ? [.. sizes.OrderBy(s => s.Width)] : [];

    /// <summary>Storage names a size in the address: <c>…/1280x720/name.jpg</c>.</summary>
    private string Sized((int Width, int Height) size) => Size().Replace(Url, $"/{size.Width}x{size.Height}/", 1);

    [System.Text.RegularExpressions.GeneratedRegex(@"/[0-9]{1,5}x[0-9]{1,5}/(?=[^/?#]+(?:[?#]|$))", System.Text.RegularExpressions.RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial System.Text.RegularExpressions.Regex Size();
}

/// <summary>A page of a public list and what it is about (null for <see cref="SiteListKind.All"/> and
/// <see cref="SiteListKind.PostKind"/>).</summary>
public sealed record SiteList(string Language, int Page, int PageSize, int Total, SiteSubject? Subject, IReadOnlyList<SiteListEntry> Items)
{
    /// <summary>How many pages the list has (at least one).</summary>
    public int Pages => Math.Max(1, (int)Math.Ceiling(Total / (double)Math.Max(1, PageSize)));
}

/// <summary>
/// The source could not answer (it is down, refused, or answered something unexpected). It is never "not found" or "no
/// design": the site answers 503 and caches nothing.
/// </summary>
public sealed class SiteSourceException(string message, Exception? inner = null) : Exception(message, inner);
