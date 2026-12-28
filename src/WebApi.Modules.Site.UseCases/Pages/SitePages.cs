using System.Text.Json.Nodes;
using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Modules.Site.UseCases.Ads;
using soft.square.net.WebApi.Modules.Site.UseCases.Audience;
using soft.square.net.WebApi.Modules.Site.UseCases.Brand;
using soft.square.net.WebApi.Modules.Site.UseCases.Events;
using soft.square.net.WebApi.Modules.Site.UseCases.Formats;
using soft.square.net.WebApi.Modules.Site.UseCases.Seo;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;
using soft.square.net.WebApi.Modules.Site.UseCases.Templates;
using soft.square.net.WebApi.Modules.Site.UseCases.Tournaments;
using soft.square.net.WebApi.Modules.Site.UseCases.Widgets;

namespace soft.square.net.WebApi.Modules.Site.UseCases.Pages;

/// <param name="Path">The site path asked for, decoded, without its leading slash (<c>en/news/some-slug</c>).</param>
/// <param name="Lang">The <c>?lang=</c> of the request.</param>
/// <param name="AcceptLanguage">The browser's languages; used for error pages only.</param>
/// <param name="BaseUrl">The site's absolute address without a trailing slash, for the sitemap; null when unknown.</param>
/// <param name="Format">The <c>?format=</c> of the request: a post's page in that format (a variant), not indexed.</param>
public sealed record SiteRequest(string Path, string? Lang = null, string? AcceptLanguage = null, string? BaseUrl = null,
    string? Format = null)
{
    /// <summary>The host name the reader asked (the gateway's <c>X-Forwarded-Host</c>), lower case; null when unknown.</summary>
    public string? Host { get; init; }

    /// <summary><c>http</c> or <c>https</c>, as the reader asked.</summary>
    public string Scheme { get; init; } = "https";

    /// <summary>The query string as sent, without its <c>?</c>; null when there is none.</summary>
    public string? Query { get; init; }

    /// <summary>The <c>?page=</c> of a list page.</summary>
    public string? Page { get; init; }

    /// <summary>The tenant's name: the site's name when Module.Seo gives none.</summary>
    public string? SiteName { get; init; }

    /// <summary>The device the reader's browser says it is (client hints, then the user agent); a post's web page is shown in this view.</summary>
    public SiteView Device { get; init; } = SiteView.Desktop;

    /// <summary>The <c>?token=</c> of a newsletter page (the link of a mail), at most 512 characters.</summary>
    public string? Token { get; init; }
}

/// <summary>How a browser or a CDN may keep an answer.</summary>
public enum SiteCaching
{
    /// <summary>A page: it may be kept and is checked again (or after <see cref="SiteOptions.BrowserCacheSeconds"/>).</summary>
    Page,
    /// <summary>A redirect or "not here": checked again every time, so an address can come back or move again.</summary>
    Revalidate,
    /// <summary>A failure: not kept at all.</summary>
    Never,
    /// <summary>A file whose address carries its version: kept for a year.</summary>
    Immutable
}

/// <param name="NoIndex">Search engines must not index it (<c>X-Robots-Tag: noindex</c>): a format variant, a thin tag, or
/// every answer of a site that may not be indexed.</param>
/// <param name="CacheControl">The <c>Cache-Control</c> Module.Seo gave a crawl file, instead of <paramref name="Caching"/>'s.</param>
public sealed record SiteResponse(int Status, string? ContentType, string Body, SiteCaching Caching,
    string? Location = null, string? ContentSecurityPolicy = null, bool VariesByLanguage = false, bool NoIndex = false,
    string? CacheControl = null, bool VariesByView = false)
{
    public const string Html = "text/html; charset=utf-8";
}

/// <summary>
/// The public site: what each address answers (scoped). It reads published data through <see cref="ISiteSource"/> and
/// Module.Seo's settings through <see cref="SiteSeoReader"/>. In this order:
/// <list type="number">
/// <item>another site host: 301 to the language's host (Module.Seo's <c>hosts</c>) or the primary host;</item>
/// <item>Module.Seo's manual redirects (301, 302, 410);</item>
/// <item><c>/</c>: 301 to the default language's home page, <c>/{language}/</c> (never chosen by the reader's IP);</item>
/// <item>the crawl files, forwarded to Module.Seo: <c>robots.txt</c>, <c>.well-known/tdmrep.json</c>, the sitemaps,
/// <c>llms.txt</c> and the feeds (Site's plain sitemap and <c>robots.txt</c> without it);</item>
/// <item><c>/ads.txt</c> and <c>/app-ads.txt</c>: the Ads Server's, on any host, before any redirect;</item>
/// <item><c>/amp/{language}/…</c>: the post's AMP page, or 301 to its page while the tenant's AMP is off;</item>
/// <item><c>/{language}/</c>, <c>/{language}/{term-slug}</c>, <c>/{language}{tagPrefix}/{slug}</c>: the home, section and
/// tag pages, <c>?page=2</c> and on;</item>
/// <item><c>/{language}/{urlPrefix}</c>: the list page of a post kind that has one, where no section or tag page is;</item>
/// <item>any other address: a post (Content answers 301 for old addresses and <c>?lang=</c>), or 410, or 404;
/// <c>?format={key}</c>: the post in one of the site's formats (a variant, never indexed). A post's web page gets the
/// display ads of the Ads Server (<see cref="AdsInjection"/>), never failing for them.</item>
/// </list>
/// A source that cannot answer makes a 503, never a 404 and never the default template. While the environment may not be
/// indexed, every answer is <c>noindex</c> and pages show a "staging" ribbon.
/// </summary>
public sealed class SitePages(ISiteSource source, ISiteState state, DefaultTemplate template,
    IOptionsMonitor<SiteOptions> options, ILogger<SitePages> log, ISiteFormats formats, SiteSeoReader seo,
    IAppLinkFiles? appLinks = null, SiteAds? ads = null, IAudienceSource? audience = null, SiteWidgets? widgets = null,
    SiteTemplates? templates = null, ITournamentsSource? tournaments = null, ModulePages.IModulePagesSource? modulePages = null,
    ISiteBrand? brand = null)
{
    /// <summary>The ads.txt files, answered by the tenant's Ads Server on any host; never redirected (crawlers read them per host).</summary>
    public static readonly IReadOnlySet<string> AdsTxtPaths = new HashSet<string>(StringComparer.Ordinal) { "ads.txt", "app-ads.txt" };

    /// <summary>The app-link files, answered by the Readers service; never redirected (Android and Apple refuse a redirect).</summary>
    public static readonly IReadOnlySet<string> AppLinkPaths =
        new HashSet<string>(StringComparer.Ordinal) { ".well-known/assetlinks.json", ".well-known/apple-app-site-association" };

    /// <summary>The highest <c>?page=</c> a list page answers.</summary>
    public const int MaxPage = 10_000;

    /// <summary>The settings this request follows, once read (the language of its error pages).</summary>
    private SiteSettings? _settings;

    /// <summary>The tenant's brand, once this request's page has the site's header; null: no header (an AMP page) or no brand.</summary>
    private SiteBrand? _brand;

    /// <summary>The page with the tenant's icon and stylesheet, when it has the site's header.</summary>
    private SiteResponse Branded(SiteResponse page) => _brand is null ? page : _brand.Apply(page);

    public async Task<SiteResponse> GetAsync(SiteRequest request, CancellationToken ct)
    {
        var lang = SiteAddress.IsCulture(request.Lang) ? request.Lang : null;
        try
        {
            if (request.Path == FormatScript.File)
                return new SiteResponse(200, FormatScript.ContentType, FormatScript.Text, SiteCaching.Immutable);
            if (AppLinkPaths.Contains(request.Path)) return await AppLinkAsync(request, ct);
            if (AdsTxtPaths.Contains(request.Path)) return await AdsTxtAsync(request, lang, ct);
            var settings = _settings = await seo.SettingsAsync(ct);
            var response = Branded(await AnswerAsync(request, lang, settings, ct));
            return settings.Indexable || response.NoIndex ? response : response with { NoIndex = true };
        }
        catch (SiteSourceException e)
        {
            log.LogWarning(e, "The site could not answer /{Path}", request.Path);
            var text = SiteText.For(ErrorCulture(request, lang));
            return Message(503, text, text.UnavailableTitle, text.UnavailableText, SiteCaching.Never);
        }
    }

    private async Task<SiteResponse> AnswerAsync(SiteRequest request, string? lang, SiteSettings settings, CancellationToken ct)
    {
        // One trailing slash is the home page's (/en/); on any other address it is taken off below.
        var trailing = request.Path.EndsWith('/');
        var path = trailing ? request.Path[..^1] : request.Path;
        var segments = path.Length == 0 ? [] : SiteAddress.Segments(path);
        if (segments is null || (trailing && path.Length == 0)) return NotFound(request, lang);
        var urls = new SiteUrls(settings, request);

        if (HostRedirect(request, settings, segments) is { } elsewhere) return elsewhere;

        if (settings.Seo == SeoState.Active
            && (await seo.RedirectsAsync(settings, ct)).Match("/" + request.Path, request.Query) is { } manual)
            return manual.Status == 410
                ? Gone(request, lang)
                : new SiteResponse(manual.Status, null, "", SiteCaching.Revalidate, Location: RedirectTable.Location(manual.To!));

        // The newsletter pages, with or without a language folder (/newsletter, /ar/newsletter/confirm). Off, their addresses
        // are ordinary ones: a section or a post called "newsletter" is served there.
        if (options.CurrentValue.Audience.Enabled && audience is not null)
        {
            var folder = segments.Length > 0 ? settings.LanguageOf(segments[0]) : null;
            if (AudiencePages.Match(folder is null ? segments : segments[1..]) is { } audiencePage)
                return await AudienceAsync(request, lang ?? folder, settings, audiencePage, ct);
        }

        if (segments.Length == 0)
            return Redirect(SiteUrls.Home(settings.LanguageOf(lang) ?? HostLanguage(request, settings) ?? settings.DefaultLanguage));

        if (CrawlPath(segments, settings) is { } file) return await FileAsync(request, lang, settings, file, ct);

        if (segments[0] == SiteAddress.Amp && segments.Length > 1) return await AmpAsync(request, lang, settings, urls, segments[1..], ct);

        if (options.CurrentValue.Tournaments is { Enabled: true } tournamentOptions && tournaments is not null
            && settings.LanguageOf(segments[0]) is { } tournamentLanguage && segments.Length > 1 && segments[1] == tournamentOptions.Prefix)
            return await TournamentAsync(request, lang, settings, tournamentOptions, tournamentLanguage, segments, trailing, ct);

        if (modulePages is not null && segments.Length > 1 && settings.LanguageOf(segments[0]) is { } modulePageLanguage
            && ModulePagesAt(segments[1]) is { } modulePageOptions)
            return await ModulePageAsync(request, lang, settings, modulePageOptions, modulePageLanguage, segments, trailing, ct);

        if (settings.LanguageOf(segments[0]) is { } language && ListOf(segments, settings) is { } list)
        {
            var canonical = ListPath(settings, list.Kind, language, list.Subject);
            // The language in its own letters (/EN/ → /en/), the home page with its slash, the others without.
            if (segments[0] != language || trailing != (list.Kind == SiteListKind.All))
                return Redirect(canonical + PageQuery(request.Page));
            return await ListPageAsync(request, lang, settings, urls, language, list.Kind, list.Subject, ct, segments);
        }

        if (segments.Length < 2) return NotFound(request, lang);
        if (trailing) return Redirect(SiteAddress.Encode("/" + path) + (request.Query is { Length: > 0 } q ? "?" + q : ""));
        if (request.Format is not null) return await VariantAsync(request, lang, settings, urls, "/" + path, ct);
        var answer = await PostAsync(request, lang, settings, urls, "/" + path, ct);
        // A tag page without its language (an editor's keyword link, /tags/12, followed outside the site's pages).
        if (answer.Status == 404 && TagSubject(segments, settings) is { } tag)
            return Redirect(ListPath(settings, SiteListKind.Concept,
                settings.LanguageOf(lang) ?? HostLanguage(request, settings) ?? settings.DefaultLanguage, tag));
        // A kind's prefix with a slash in it looks like a post's address: its list, when no post is there.
        return answer.Status == 404 && segments.Length > 2 && settings.LanguageOf(segments[0]) is { } culture
               && await KindAtAsync(segments, ct) is { } kind
            ? await KindListAsync(request, lang, settings, urls, segments, culture, kind, ct)
            : answer;
    }

    // ---- hosts --------------------------------------------------------------------------------------------------------

    /// <summary>
    /// A page of a language on another host than that language's (or the primary host): 301 there, path and query kept.
    /// An address without a language (a crawl file) is served on any of the site's hosts; on any other host it goes to the
    /// primary host. Nothing moves while Module.Seo names no primary host.
    /// </summary>
    private static SiteResponse? HostRedirect(SiteRequest request, SiteSettings settings, string[] segments)
    {
        if (request.Host is not { Length: > 0 } host || settings.PrimaryHost is null) return null;
        var first = segments.Length == 0 ? null : segments[0] == SiteAddress.Amp && segments.Length > 1 ? segments[1] : segments[0];
        var language = settings.LanguageOf(first);
        var target = language is not null ? settings.HostOf(language) : settings.IsSiteHost(host) ? null : settings.PrimaryHost;
        if (target is null || SameHost(target, host)) return null;
        var location = $"{SiteUrls.OnHost(request, target)}/{SiteAddress.Encode(request.Path)}"
                       + (request.Query is { Length: > 0 } query ? "?" + query : "");
        return new SiteResponse(301, null, "", SiteCaching.Revalidate, Location: location);
    }

    /// <summary>The language whose own host the request came on (<c>/</c> on <c>en.example.com</c> is English), if any.</summary>
    private static string? HostLanguage(SiteRequest request, SiteSettings settings) =>
        request.Host is { } host && !SameHost(host, settings.PrimaryHost ?? "")
            ? settings.Languages.FirstOrDefault(l => settings.Hosts.TryGetValue(l, out var h) && SameHost(h, host))
            : null;

    private static bool SameHost(string a, string b) => string.Equals(WithoutPort(a), WithoutPort(b), StringComparison.OrdinalIgnoreCase);

    private static string WithoutPort(string host)
    {
        var colon = host.LastIndexOf(':');
        return colon > 0 && !host.EndsWith(']') ? host[..colon] : host;
    }

    // ---- crawl files --------------------------------------------------------------------------------------------------

    /// <summary>
    /// The path of a crawl file Module.Seo answers, or null: <c>robots.txt</c>, <c>.well-known/tdmrep.json</c>,
    /// <c>sitemap.xml</c> and <c>sitemap-*.xml</c>, <c>llms.txt</c>, and the feeds of the home, section and tag pages
    /// (<c>{language}/feed.xml</c>, <c>{language}/{term-slug}/atom.xml</c>, <c>{language}{tagPrefix}/{slug}/feed.xml</c>).
    /// </summary>
    private static string? CrawlPath(string[] segments, SiteSettings settings)
    {
        switch (segments)
        {
            case ["robots.txt"] or [".well-known", "tdmrep.json"] or ["sitemap.xml"] or ["llms.txt"]:
                return string.Join('/', segments);
            case [var file] when file.StartsWith("sitemap-", StringComparison.Ordinal) && file.EndsWith(".xml", StringComparison.Ordinal):
                return file;
        }
        if (segments.Length < 2 || segments[^1] is not ("feed.xml" or "atom.xml") || settings.LanguageOf(segments[0]) is null) return null;
        var page = segments[..^1];
        return page.Length is 1 or 2 || IsTagPage(page, settings) ? string.Join('/', segments) : null;
    }

    private async Task<SiteResponse> FileAsync(SiteRequest request, string? lang, SiteSettings settings, string path, CancellationToken ct)
    {
        if (settings.Seo == SeoState.Unavailable)
            throw new SiteSourceException($"Module.Seo could not be asked for /{path}.");
        if (settings.Seo == SeoState.Active)
        {
            if (path == "llms.txt" && !settings.LlmsTxt) return NotFound(request, lang);
            if (await seo.FileAsync(settings, path, ct) is { } file)
                return file.Status switch
                {
                    200 => new SiteResponse(200, file.ContentType ?? "text/plain; charset=utf-8", file.Body, SiteCaching.Page,
                        CacheControl: file.CacheControl),
                    404 => NotFound(request, lang),
                    _ => throw new SiteSourceException($"Module.Seo answered {file.Status} for /{path}.")
                };
            // Module.Seo went away since its settings were read: the plain files, as without it.
        }
        return path switch
        {
            "robots.txt" => Robots(request, settings),
            "sitemap.xml" when settings.Indexable => await SitemapAsync(request, lang, null, ct),
            _ when settings.Indexable && SitemapNumber(path) is { } n => await SitemapAsync(request, lang, n, ct),
            _ => NotFound(request, lang)
        };
    }

    /// <summary>
    /// Site's plain sitemap, without Module.Seo: every published address. Its addresses are absolute, so it needs the
    /// site's address.
    /// </summary>
    private async Task<SiteResponse> SitemapAsync(SiteRequest request, string? lang, int? file, CancellationToken ct)
    {
        if (request.BaseUrl is not { } baseUrl) return NotFound(request, lang);
        var page = await source.ListPublishedAsync(file ?? 1, Sitemaps.PostsPerFile, ct);
        var files = Sitemaps.FileCount(page.Total);
        if (file > files) return NotFound(request, lang);
        var xml = file is null && files > 1 ? Sitemaps.Index(baseUrl, files) : Sitemaps.Urls(baseUrl, page.Items);
        return new SiteResponse(200, "application/xml; charset=utf-8", xml, SiteCaching.Page);
    }

    /// <summary>Site's plain <c>robots.txt</c>, without Module.Seo: everything allowed, or nothing while the site may not be indexed.</summary>
    private static SiteResponse Robots(SiteRequest request, SiteSettings settings) =>
        new(200, "text/plain; charset=utf-8",
            !settings.Indexable
                ? "User-agent: *\nDisallow: /\n"
                : "User-agent: *\nAllow: /\n" + (request.BaseUrl is { } baseUrl ? $"\nSitemap: {baseUrl}/sitemap.xml\n" : ""),
            SiteCaching.Page);

    /// <summary><c>sitemap-{n}.xml</c>, n from 1, written one way only.</summary>
    private static int? SitemapNumber(string file)
    {
        const string start = "sitemap-", end = ".xml";
        if (!file.StartsWith(start, StringComparison.Ordinal) || !file.EndsWith(end, StringComparison.Ordinal)
            || file.Length <= start.Length + end.Length) return null;
        var digits = file[start.Length..^end.Length];
        return int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var n)
               && n is >= 1 and <= Sitemaps.MaxFiles && digits[0] != '0'
            ? n
            : null;
    }

    /// <summary>The folder of the authors' pages: <c>/{language}/authors/{address}</c>.</summary>
    private const string AuthorsSegment = "authors";

    /// <summary>The page of an author of a post in the language; null for an author without an address.</summary>
    internal static string? AuthorPath(SiteAuthor author, string language) =>
        author.Slug is { } slug ? SiteAddress.Encode($"/{language}/{AuthorsSegment}/{slug}") : null;

    // ---- list pages ---------------------------------------------------------------------------------------------------

    /// <summary>Which list page a path of a language is: its home (one segment), a section (two), or a tag page.</summary>
    private static (SiteListKind Kind, string? Subject)? ListOf(string[] segments, SiteSettings settings) =>
        segments.Length switch
        {
            1 => (SiteListKind.All, null),
            _ when IsTagPage(segments, settings) => (SiteListKind.Concept, segments[^1]),
            3 when segments[1] == AuthorsSegment => (SiteListKind.Author, segments[2]),
            2 => (SiteListKind.Term, segments[1]),
            _ => null
        };

    /// <summary><c>{language}{tagPrefix}/{slug}</c>.</summary>
    private static bool IsTagPage(string[] segments, SiteSettings settings)
    {
        var prefix = settings.TagSegments;
        return prefix.Count > 0 && segments.Length == prefix.Count + 2 && segments[1..^1].SequenceEqual(prefix, StringComparer.Ordinal);
    }

    /// <summary>
    /// The concept of a tag address without a language: <c>{tagPrefix}/{slug}</c>, or <c>/tags/{id}</c> as an editor's keyword
    /// link is stored, whatever the tenant's prefix is. Null for any other address, and without tag pages.
    /// </summary>
    private static string? TagSubject(string[] segments, SiteSettings settings)
    {
        var prefix = settings.TagSegments;
        if (prefix.Count == 0) return null;
        if (segments.Length == prefix.Count + 1 && segments[..^1].SequenceEqual(prefix, StringComparer.Ordinal)) return segments[^1];
        return segments is [var first, var id] && $"/{first}/" == PageInjection.EditorKeywordPath && id.Length <= 10 && id.All(char.IsAsciiDigit) ? id : null;
    }

    /// <summary>A list page's path, encoded: <c>/en/</c>, <c>/en/politics</c>, <c>/en/tags/metro</c>.</summary>
    private static string ListPath(SiteSettings settings, SiteListKind kind, string language, string? subject) => kind switch
    {
        SiteListKind.Term => SiteAddress.Encode($"/{language}/{subject}"),
        SiteListKind.Concept => SiteAddress.Encode($"/{language}{settings.TagPrefix}/{subject}"),
        SiteListKind.Author => SiteAddress.Encode($"/{language}/{AuthorsSegment}/{subject}"),
        SiteListKind.PostKind => SiteAddress.Encode($"/{language}/{subject}"), // the kind's URL prefix
        _ => SiteUrls.Home(language)
    };

    /// <summary>The post kind whose list page is at <c>{language}/{urlPrefix}</c>, if any.</summary>
    private async Task<SitePostKind?> KindAtAsync(string[] segments, CancellationToken ct)
    {
        var prefix = string.Join('/', segments[1..]);
        return (await source.ListKindsAsync(ct)).FirstOrDefault(k => k.UrlPrefix == prefix);
    }

    private Task<SiteResponse> KindListAsync(SiteRequest request, string? lang, SiteSettings settings, SiteUrls urls, string[] segments,
        string folder, SitePostKind kind, CancellationToken ct)
    {
        // The same rules as for the other lists: the language in its own letters, no trailing slash.
        if (segments[0] != folder || request.Path.EndsWith('/'))
            return Task.FromResult(Redirect(ListPath(settings, SiteListKind.PostKind, folder, kind.UrlPrefix) + PageQuery(request.Page)));
        return ListPageAsync(request, lang, settings, urls, folder, SiteListKind.PostKind, kind.UrlPrefix, ct, postKind: kind);
    }

    private static string PageQuery(int page) => page > 1 ? "?page=" + page.ToString(CultureInfo.InvariantCulture) : "";

    private static string PageQuery(string? page) => ParsePage(page) is { } n ? PageQuery(n) : "";

    /// <summary><c>?page=</c>: 1 when absent; null when it is not a page number (2 to <see cref="MaxPage"/>, or 1).</summary>
    private static int? ParsePage(string? page) =>
        page is null ? 1
        : int.TryParse(page, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n is >= 1 and <= MaxPage && page[0] != '0' ? n
        : null;

    /// <summary>
    /// The home, a section, a tag or a post kind's page: a page of Content's list in the language, each post in the site's list display,
    /// with Module.Seo's head values (title with " – page 2", description, <c>noindex</c> of a thin tag), its own canonical
    /// address per page, breadcrumbs, JSON-LD, the feeds and, on the home page, the page in the other languages.
    /// </summary>
    private async Task<SiteResponse> ListPageAsync(SiteRequest request, string? lang, SiteSettings settings, SiteUrls urls,
        string language, SiteListKind kind, string? subject, CancellationToken ct, string[]? segments = null,
        SitePostKind? postKind = null)
    {
        // ?lang= names another language: the same page there.
        if (settings.LanguageOf(lang) is { } asked && asked != language)
            return Redirect(ListPath(settings, kind, asked, subject));
        if (ParsePage(request.Page) is not { } page) return NotFound(request, lang);
        var path = ListPath(settings, kind, language, subject);
        // The first page has one address: without ?page=1.
        if (request.Page is not null && page == 1) return Redirect(path);

        var o = options.CurrentValue;
        var pageSize = Math.Clamp(o.ListPageSize, 1, 100);
        var display = ListDisplay();
        // The tenant's template of this kind of page, if any: it may set the list's view and size. Fail open: none, and the
        // page is the built-in one.
        var templateKind = kind switch
        {
            SiteListKind.All => TemplateKinds.Home,
            SiteListKind.Term => TemplateKinds.Section,
            SiteListKind.Concept => TemplateKinds.Tag,
            SiteListKind.Author => TemplateKinds.Author,
            SiteListKind.PostKind => TemplateKinds.PostKind,
            _ => null
        };
        var layout = templates is null || templateKind is null ? null : await templates.PageAsync(templateKind, language, ct,
            kind == SiteListKind.Term ? subject : null);
        if (layout?.Main is { } main)
        {
            pageSize = main.Limit ?? pageSize;
            display = main.Display ?? display;
        }
        var list = await source.ListAsync(new SiteListQuery(language, kind, postKind?.Key ?? subject, page, pageSize, display), ct);
        // No section, tag or author page with something on it at this address: a post kind's list may be there.
        if (segments is not null && kind != SiteListKind.All && (list?.Subject is null || list.Total == 0)
            && await KindAtAsync(segments, ct) is { } atPath)
            return await KindListAsync(request, lang, settings, urls, segments, language, atPath, ct);
        if (list is null || (kind is not (SiteListKind.All or SiteListKind.PostKind) && list.Subject is null)) return NotFound(request, lang);
        // An id, or the slug in other letters: the page at the subject's own slug.
        if (list.Subject is { } named && named.Slug != subject && SiteAddress.Segments(named.Slug) is [_])
            return Redirect(ListPath(settings, kind, language, named.Slug) + PageQuery(page));
        // Past the last page; and a section or tag with no posts yet is no page at all (as a thin tag is not indexed), but a
        // section the menu links to says that it has none yet. An author's page stands without posts: it says who they are.
        var empty = kind == SiteListKind.Term && page == 1 && list.Items.Count == 0;
        if (empty ? !await InMenuAsync(settings, language, list.Subject!, ct)
                : list.Items.Count == 0 && (page > 1 || kind is SiteListKind.Concept or SiteListKind.PostKind))
            return NotFound(request, lang);

        var text = SiteText.For(language);
        var homeHead = await seo.HeadAsync(settings, new SeoHeadQuery(SeoHeadQuery.Home, language, 1), ct);
        var siteName = homeHead?.Title ?? request.SiteName ?? request.Host ?? "";
        var name = postKind?.NameIn(language) ?? list.Subject?.Name;
        var head = kind == SiteListKind.All && page == 1
            ? homeHead
            : await seo.HeadAsync(settings, kind switch
            {
                SiteListKind.Term or SiteListKind.PostKind => new SeoHeadQuery(SeoHeadQuery.Section, language, page, name,
                    list.Subject?.Description),
                SiteListKind.Concept => new SeoHeadQuery(SeoHeadQuery.Tag, language, page, name, list.Subject?.Description, list.Subject?.Id),
                _ => new SeoHeadQuery(SeoHeadQuery.Home, language, page)
            }, ct);
        if (kind == SiteListKind.Author) head = null; // Module.Seo has no head values for authors yet
        var suffix = page > 1 ? " – " + text.PageOf(page) : "";
        head ??= new SeoHead(name is null ? siteName + suffix : $"{name}{suffix} – {siteName}", list.Subject?.Description, false);

        var homePath = SiteUrls.Home(language);
        var homeUrl = urls.Absolute(language, homePath);
        var canonical = urls.Absolute(language, path + PageQuery(page));
        var crumbs = name is null ? [] : new List<Crumb> { new(text.Home, homePath), new(name) };
        var itemList = SiteJsonLd.ItemList(list.Items.Select(i => urls.Absolute(language, SiteAddress.Encode(i.Path))), (page - 1) * pageSize + 1);
        var jsonLd = kind == SiteListKind.All
            ? SiteJsonLd.Graph(
                SiteJsonLd.WebSite(homeUrl, siteName, language, urls.Origin(null) + "/#publisher"),
                SiteJsonLd.Publisher(PublisherInfo.Of(urls.Origin(null), await seo.ProfileAsync(settings, language, ct), siteName)
                    ?? new PublisherInfo(urls.Origin(null) + "/#publisher", urls.Origin(null) + "/", siteName)),
                itemList)
            : SiteJsonLd.CollectionPage(
                new CollectionPageInfo(canonical, name + suffix, list.Subject?.Description, language,
                    kind is SiteListKind.Concept or SiteListKind.Author ? list.Subject : null, homeUrl, siteName),
                itemList,
                SiteJsonLd.BreadcrumbList([new Crumb(text.Home, homeUrl), new Crumb(name!)]));

        var feedPath = path.TrimEnd('/');
        // The tenant's widgets (fail open: none without the Widgets module, or when it fails).
        var (widgetKind, widgetArea) = kind switch
        {
            SiteListKind.Term => (WidgetsQuery.SectionKind, WidgetAreas.SectionSidebar),
            SiteListKind.Concept => (WidgetsQuery.Tag, WidgetAreas.TagSidebar),
            _ => (WidgetsQuery.Home, WidgetAreas.HomeSidebar)
        };
        var listWidgets = widgets is null || kind is SiteListKind.Author or SiteListKind.PostKind ? null
            : await widgets.PageAsync(new WidgetsQuery(widgetKind, language, Section: kind == SiteListKind.Term ? list.Subject?.Id : null), ct);
        // The home page in each language (page 1 only); sections and tags list other posts in each language.
        List<Alternate>? homeAlternates = kind == SiteListKind.All && page == 1 && settings.Languages.Count > 1
            ? [.. settings.Languages.Select(l => new Alternate(l, urls.Absolute(l, SiteUrls.Home(l)))),
                new Alternate(Alternate.Default, urls.Absolute(null, "/"))]
            : null;
        var model = new ListPageModel
        {
            Culture = language,
            Title = head.Title,
            Description = head.Description,
            Heading = name ?? siteName,
            Intro = list.Subject?.Description,
            Canonical = canonical,
            NoIndex = empty || head.NoIndex || !settings.Indexable,
            Items = list.Items,
            Empty = empty ? text.NoPosts : null,
            Page = page,
            Pages = list.Pages,
            Previous = page > 1 ? path + PageQuery(page - 1) : null,
            Next = page < list.Pages ? path + PageQuery(page + 1) : null,
            Breadcrumbs = crumbs,
            Alternates = homeAlternates,
            Feeds = settings.Seo == SeoState.Active && !empty && kind is not (SiteListKind.Author or SiteListKind.PostKind)
                ? [new FeedLink(FeedLink.Rss, (name ?? siteName) + " – RSS", feedPath + "/feed.xml"),
                    new FeedLink(FeedLink.Atom, (name ?? siteName) + " – Atom", feedPath + "/atom.xml")]
                : [],
            JsonLd = SiteJsonLd.Script(jsonLd),
            Frame = await FrameAsync(request, settings, language, homeAlternates
                ?? await ListLanguagesAsync(settings, urls, language, kind, postKind?.Key ?? list.Subject?.Id, path, ct), ct, path),
            Widgets = listWidgets,
            Layout = layout is null ? null : await ArrangeAsync(layout, settings, language, page, pageSize, display, list.Items, ct,
                own: (kind, postKind?.Key ?? list.Subject?.Slug)),
            SidebarArea = widgetArea,
            Stylesheets = ListStylesheets(),
            Photo = kind == SiteListKind.Author ? list.Subject?.Image : null,
            Links = kind == SiteListKind.Author ? list.Subject?.Links : null
        };
        var html = template.List(model);
        if (!settings.Indexable) html = PageInjection.AtBodyStart(html, PageInjection.Ribbon(text));
        // A Widgets slider on the page: MudTail's script plays it, so the policy allows the site's own scripts.
        var sliding = SliderScript.Needed(html);
        if (sliding) html = SliderScript.Inject(html);
        return new SiteResponse(200, SiteResponse.Html, html, SiteCaching.Page, ContentSecurityPolicy: sliding ? SliderScript.ListCsp : DefaultTemplate.ListCsp,
            NoIndex: model.NoIndex);
    }

    /// <summary>
    /// The template's rows with each posts region's list. The lists are asked together. A post shows once: a posts region
    /// skips what an earlier region showed, and the main list drops (on its first page) what was shown above it. Page 2
    /// and later keep the main list and the sidebar areas only.
    /// </summary>
    /// <param name="own">The page's own list, for the regions that take their posts from it; null on a post page.</param>
    private async Task<IReadOnlyList<IReadOnlyList<LayoutCell>>> ArrangeAsync(PageLayout layout, SiteSettings settings, string language, int page,
        int pageSize, string display, IReadOnlyList<SiteListEntry> mainItems, CancellationToken ct, string? exclude = null,
        (SiteListKind Kind, string? Subject)? own = null)
    {
        // On a post page the main region is the article: it has no list, and no other list repeats the post.
        if (exclude is not null) pageSize = 0;
        var rows = layout.Rows.Select(row => (Total: row.Sum(r => r.Width), Regions: row.Where(r => page == 1
            || r.Type == RegionTypes.Main || (r.Type == RegionTypes.Widgets && r.Area!.EndsWith(".sidebar", StringComparison.Ordinal))).ToList()))
            .Where(row => row.Regions.Count > 0).ToList();

        // Ask for enough to make up for what earlier regions may have taken.
        var asked = new Dictionary<LayoutRegion, Task<SiteList?>>(ReferenceEqualityComparer.Instance);
        var before = exclude is null ? 0 : 1;
        // A block also makes up for a neighbor that picks first, and looks further for a picture.
        var neighbors = ListBlocks.PictureReach + rows.SelectMany(r => r.Regions).Where(r => r.Block is not null).Select(r => r.Limit ?? DefaultPosts).DefaultIfEmpty().Max() * 3;
        foreach (var region in rows.SelectMany(r => r.Regions))
        {
            if (region.Type == RegionTypes.Main) before += pageSize;
            if (region.Type != RegionTypes.Posts || QueryOf(region, language, display, before + (region.Block is null ? 0 : neighbors), own) is not { } query) continue;
            asked[region] = templates!.ListAsync(source, query, ct);
            before += region.Limit ?? DefaultPosts;
        }
        await Task.WhenAll(asked.Values);

        var shown = new HashSet<string>(StringComparer.Ordinal);
        if (exclude is not null) shown.Add(exclude);
        var arranged = new List<IReadOnlyList<LayoutCell>>();
        foreach (var (total, regions) in rows)
        {
            var filled = new Dictionary<LayoutRegion, LayoutCell>(ReferenceEqualityComparer.Instance);
            // A block that opens with a large story picks before its neighbors: the newest story leads, wherever its column is.
            foreach (var region in regions.OrderBy(r => r.Block switch { ListBlocks.Lead => 0, ListBlocks.Feature or ListBlocks.Digest => 1, _ => 2 }))
            {
                IReadOnlyList<SiteListEntry> items = [];
                string? more = null;
                if (region.Type == RegionTypes.Main)
                {
                    items = page == 1 ? [.. mainItems.Where(i => !shown.Contains(i.PublicId))] : mainItems;
                }
                else if (region.Type == RegionTypes.Posts)
                {
                    if (!asked.TryGetValue(region, out var task) || await task is not { } found
                        || (region.Source is "term" or "concept" && found.Subject is null)) continue;
                    var limit = region.Limit ?? DefaultPosts;
                    var candidates = found.Items;
                    // The page's own posts: those of its first page only, or one would show again on a later page.
                    if (region.Source == RegionSources.Page) candidates = [.. candidates.Where(i => mainItems.Any(m => m.PublicId == i.PublicId))];
                    var fresh = candidates.Where(i => !shown.Contains(i.PublicId));
                    // A section's block that would stand half empty shows again what the page had already.
                    if (region.Block is not null && region.Source is not ("latest" or RegionSources.Page)) fresh = fresh.Concat(candidates.Where(i => shown.Contains(i.PublicId)));
                    items = [.. ListBlocks.Order(region.Block, fresh, limit).Take(limit)];
                    if (items.Count == 0) continue;
                    if (region.Block is not null && region.Source != RegionSources.Page && found.Subject is { } subject)
                        more = ListPath(settings, region.Source == "term" ? SiteListKind.Term : SiteListKind.Concept, language, subject.Slug);
                }
                shown.UnionWith(items.Select(i => i.PublicId));
                filled[region] = new LayoutCell(region, items, more);
            }
            var cells = regions.Where(filled.ContainsKey).Select(r => filled[r]).ToList();
            if (cells.Count > 0) arranged.Add(Widen(cells, total));
        }
        return arranged;
    }

    private const int DefaultPosts = 6;

    /// <summary>
    /// The site's header and footer in a language: named as the publication profile names it, else as the home page is titled,
    /// else after the tenant or the host.
    /// </summary>
    private async Task<SiteFrame> FrameAsync(SiteRequest request, SiteSettings settings, string language, IReadOnlyList<Alternate>? alternates,
        CancellationToken ct, string? current = null)
    {
        var sections = await MenuAsync(settings, language, ct);
        var name = (await seo.ProfileAsync(settings, language, ct))?.Name;
        if (string.IsNullOrWhiteSpace(name)) name = (await seo.HeadAsync(settings, new SeoHeadQuery(SeoHeadQuery.Home, language, 1), ct))?.Title;
        var home = SiteUrls.Home(language);
        _brand = brand?.Current();
        // One order on every page, the site's: a post's own language comes first in its addresses.
        var order = settings.Languages.ToList();
        alternates = alternates?.OrderBy(a => order.IndexOf(a.Language) is >= 0 and var at ? at : order.Count).ToList();
        return new SiteFrame(name ?? request.SiteName ?? request.Host ?? "", home, language, alternates,
            settings.Seo == SeoState.Active ? home + "feed.xml" : null, sections, current, _brand);
    }

    /// <summary>
    /// The menu an editor made in the SiteTemplates module; without one, the sections the home page shows, in their order and
    /// with their titles.
    /// </summary>
    private async Task<IReadOnlyList<FrameLink>?> MenuAsync(SiteSettings settings, string language, CancellationToken ct)
    {
        if (templates is null) return null;
        string Href(string term) => ListPath(settings, SiteListKind.Term, language, term);
        if (await templates.MenuAsync(language, ct) is { } menu)
            return [.. menu.Entries.Select(e => new FrameLink(e.Title, Href(e.Term), [.. e.Entries.Select(s => new FrameLink(s.Title, Href(s.Term)))]))];
        return (await templates.PageAsync(TemplateKinds.Home, language, ct))?.Rows.SelectMany(r => r)
            .Where(r => r is { Type: RegionTypes.Posts, Source: "term", Title: not null, Value: not (null or "." or "..") }).DistinctBy(r => r.Value)
            .Select(r => new FrameLink(r.Title!, Href(r.Value!))).ToList();
    }

    /// <summary>
    /// The first page of a list in each language that has it, for the header's switcher; not for the page's head, as these are
    /// lists of other posts, not translations. A language whose list cannot be read is left out.
    /// </summary>
    private async Task<IReadOnlyList<Alternate>> ListLanguagesAsync(SiteSettings settings, SiteUrls urls, string language, SiteListKind kind,
        string? subject, string path, CancellationToken ct)
    {
        var found = await Task.WhenAll(settings.Languages.Where(l => l != language).Take(MaxLookups).Select(async l =>
            await ListPathInAsync(settings, l, kind, subject, ct) is { } there ? new Alternate(l, urls.Absolute(l, there)) : null));
        return [new Alternate(language, urls.Absolute(language, path)), .. found.OfType<Alternate>()];
    }

    /// <summary>A list's path in another language, by its subject's id (a slug may differ per language); null when that language has no such page.</summary>
    private async Task<string?> ListPathInAsync(SiteSettings settings, string language, SiteListKind kind, string? subject, CancellationToken ct)
    {
        if (kind == SiteListKind.All) return SiteUrls.Home(language);
        if (subject is null) return null;
        try
        {
            if (await source.ListAsync(new SiteListQuery(language, kind, subject, PageSize: 1), ct) is not { } list) return null;
            if (kind == SiteListKind.PostKind)
                return list.Total > 0 && (await source.ListKindsAsync(ct)).FirstOrDefault(k => k.Key == subject) is { } postKind
                    ? ListPath(settings, kind, language, postKind.UrlPrefix) : null;
            if (list.Subject is not { } named || SiteAddress.Segments(named.Slug) is not [_]) return null;
            // The rules of ListPageAsync: without posts, only an author and a section of the menu have a page.
            return list.Total > 0 || kind == SiteListKind.Author || (kind == SiteListKind.Term && await InMenuAsync(settings, language, named, ct))
                ? ListPath(settings, kind, language, named.Slug) : null;
        }
        catch (SiteSourceException e)
        {
            log.LogWarning(e, "The {Kind} {Subject} could not be read in {Language} for the language switcher", kind, subject, language);
            return null;
        }
    }

    /// <summary>Whether the site's menu links to a section, by its slug or its id.</summary>
    private async Task<bool> InMenuAsync(SiteSettings settings, string language, SiteSubject section, CancellationToken ct)
    {
        if (await MenuAsync(settings, language, ct) is not { } menu) return false;
        string[] paths = [ListPath(settings, SiteListKind.Term, language, section.Slug), ListPath(settings, SiteListKind.Term, language, section.Id)];
        return menu.SelectMany(l => (l.Links ?? []).Prepend(l)).Any(l => paths.Contains(l.Url));
    }

    private string[] ListStylesheets() =>
        (options.CurrentValue.ListStylesheets ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private string ListDisplay() =>
        options.CurrentValue.ListDisplay is { } display && !string.IsNullOrWhiteSpace(display) ? display.Trim() : "card";

    private static SiteListQuery? QueryOf(LayoutRegion region, string language, string display, int before,
        (SiteListKind Kind, string? Subject)? own)
    {
        var limit = Math.Min(100, (region.Limit ?? DefaultPosts) + before);
        var level = region.Title is null ? 2 : 3;
        if (region.Source == RegionSources.Page)
            return own is { } page ? new SiteListQuery(language, page.Kind, page.Subject, 1, limit, region.Display ?? display, level) : null;
        SiteListKind? kind = region.Source switch
        {
            "latest" => SiteListKind.All,
            "term" => SiteListKind.Term,
            "concept" => SiteListKind.Concept,
            "kind" => SiteListKind.PostKind,
            _ => null
        };
        // "." and ".." would change the address asked for.
        if (kind is null || (kind != SiteListKind.All && region.Value is null or "." or "..")) return null;
        return new SiteListQuery(language, kind.Value, kind == SiteListKind.All ? null : region.Value, 1,
            limit, region.Display ?? display, level);
    }

    /// <summary>The widths of a row that lost a region, spread over those that are left.</summary>
    private static List<LayoutCell> Widen(List<LayoutCell> cells, int total)
    {
        var left = cells.Sum(c => c.Region.Width);
        total = Math.Min(12, total);
        if (left >= total) return cells;
        var widths = cells.Select(c => c.Region.Width * total / left).ToList();
        widths[widths.IndexOf(widths.Max())] += total - widths.Sum();
        return [.. cells.Select((c, i) => c with { Region = c.Region with { Width = widths[i] } })];
    }

    // ---- posts --------------------------------------------------------------------------------------------------------

    private async Task<SiteResponse> PostAsync(SiteRequest request, string? lang, SiteSettings settings, SiteUrls urls, string path,
        CancellationToken ct)
    {
        var resolution = await source.ResolveAsync(path, lang, ct);
        switch (resolution.Status)
        {
            case SiteAddressStatus.Gone:
                return Gone(request, lang, resolution.GoneReason);
            case SiteAddressStatus.Moved:
                if (!SiteAddress.IsSitePath(resolution.Location))
                    throw new SiteSourceException($"The source answered a move of {path} to '{resolution.Location}', which is not a site path.");
                // A move to the same address would never end. Content's location already names the language (?lang= included).
                return resolution.Location == path ? NotFound(request, lang) : Redirect(SiteAddress.Encode(resolution.Location!));
            case SiteAddressStatus.Found when resolution.PublicId is { } publicId:
                var post = resolution.Post ?? await source.GetPostAsync(publicId, lang ?? resolution.Culture, ct);
                // Taken down between the two answers.
                if (post is null) return NotFound(request, lang);
                return await RenderAsync(request, post, path, request.Device, settings, urls, ct);
            default:
                return NotFound(request, lang);
        }
    }

    /// <summary>
    /// A post's page in one of the site's formats, for the page's script to swap in: the post's own address with
    /// <c>?format=</c>. Not indexed, and its canonical link is the post's page (whatever the render carried: one robots meta,
    /// one canonical). Standard (<c>full</c>) is the post's own page: a redirect there. A key the site does not allow is 404;
    /// a display the post's kind does not have is 204 (no content: the script keeps the post's own page).
    /// </summary>
    private async Task<SiteResponse> VariantAsync(SiteRequest request, string? lang, SiteSettings settings, SiteUrls urls, string path,
        CancellationToken ct)
    {
        var key = request.Format!;
        if (!SiteFormats.IsKey(key)) return NotFound(request, lang);
        if (key == SiteFormats.Standard) return Redirect(SiteAddress.Encode(path) + SiteAddress.Query(lang));
        if (!(await formats.GetAsync(ct)).Allows(key)) return NotFound(request, lang);

        var resolution = await source.ResolveAsync(path, lang, ct);
        switch (resolution.Status)
        {
            case SiteAddressStatus.Gone:
                return Gone(request, lang, resolution.GoneReason);
            case SiteAddressStatus.Moved when SiteAddress.IsSitePath(resolution.Location) && resolution.Location != path:
                return Redirect(SiteAddress.Encode(resolution.Location!) + "?format=" + key);
            case SiteAddressStatus.Found when resolution.PublicId is { } publicId:
                var post = resolution.Post ?? await source.GetPostAsync(publicId, lang ?? resolution.Culture, ct);
                if (post is null) return NotFound(request, lang);
                var culture = CultureOf(post);
                // The post's kind has no such display: nothing to swap in. 204, not 404: the page's script asks for the formats it
                // scores best, and a failing request on every page is noise in the reader's console and in monitoring.
                if (await source.GetFormatAsync(post.PublicId, culture, key, ct) is not { } html)
                    return new SiteResponse(204, null, "", SiteCaching.Page, NoIndex: true);
                var canonicalPath = SiteAddress.IsSitePath(post.CanonicalPath) ? post.CanonicalPath! : path;
                var language = settings.LanguageOf(culture) ?? settings.LanguageOf(canonicalPath.Split('/')[1]) ?? culture;
                var canonical = urls.Absolute(language, SiteAddress.Encode(canonicalPath));
                html = PageInjection.LocalizeKeywordLinks(html, settings.TagPrefix, settings.LanguageOf(language));
                return new SiteResponse(200, SiteResponse.Html, FormatScript.Variant(html, canonical), SiteCaching.Page, NoIndex: true);
            default:
                return NotFound(request, lang);
        }
    }

    private string CultureOf(SitePost post) =>
        SiteText.CultureOf(post.Language, post.Title + " " + post.Summary + " " + post.Body, options.CurrentValue.DefaultCulture);

    /// <summary>
    /// <c>/amp/{language}/…</c>: the AMP page of the post at <c>/{language}/…</c>; an address that moved goes to the AMP page
    /// of where it went. While the tenant's AMP is off, 301 to the post's page. The AMP addresses made before language
    /// subfolders, <c>/amp/{publicId}/{slug}</c>, go to the post's.
    /// </summary>
    private async Task<SiteResponse> AmpAsync(SiteRequest request, string? lang, SiteSettings settings, SiteUrls urls, string[] rest,
        CancellationToken ct)
    {
        if (rest is [var publicId, _] && settings.LanguageOf(publicId) is null && SiteAddress.IsPublicId(publicId))
        {
            var post = await source.GetPostAsync(publicId, lang, ct);
            if (post is null) return await IsGoneAsync(publicId, ct) ? Gone(request, lang) : NotFound(request, lang);
            return SiteAddress.IsSitePath(post.CanonicalPath)
                ? Redirect((settings.Amp ? "/" + SiteAddress.Amp : "") + SiteAddress.Encode(post.CanonicalPath!))
                : NotFound(request, lang);
        }

        var path = "/" + string.Join('/', rest);
        if (!settings.Amp) return Redirect(SiteAddress.Encode(path));
        var resolution = await source.ResolveAsync(path, lang, ct);
        switch (resolution.Status)
        {
            case SiteAddressStatus.Gone:
                return Gone(request, lang);
            case SiteAddressStatus.Moved when SiteAddress.IsSitePath(resolution.Location) && resolution.Location != path:
                return Redirect("/" + SiteAddress.Amp + SiteAddress.Encode(resolution.Location!));
            case SiteAddressStatus.Found when resolution.PublicId is { } id:
                var post = resolution.Post ?? await source.GetPostAsync(id, lang ?? resolution.Culture, ct);
                if (post is null) return NotFound(request, lang);
                return await RenderAsync(request, post, path, SiteView.Amp, settings, urls, ct);
            default:
                return NotFound(request, lang);
        }
    }

    /// <summary>
    /// The designed view of the post; the default template only when the source says it has none. Either way with the
    /// breadcrumbs, without the <c>amphtml</c> link while AMP is off, and with <c>noindex</c> and the ribbon while the
    /// site may not be indexed.
    /// </summary>
    private async Task<SiteResponse> RenderAsync(SiteRequest request, SitePost post, string path, SiteView view, SiteSettings settings, SiteUrls urls,
        CancellationToken ct)
    {
        var culture = CultureOf(post);
        var amp = view == SiteView.Amp;
        var device = view;
        if (!amp) view = SiteView.Page;
        var canonicalPath = SiteAddress.IsSitePath(post.CanonicalPath) ? post.CanonicalPath! : path;
        var language = settings.LanguageOf(culture) ?? settings.LanguageOf(canonicalPath.Split('/')[1]) ?? culture;
        var canonical = urls.Absolute(language, SiteAddress.Encode(canonicalPath));
        // AMP is never personalized.
        var chooser = amp ? null : await ChooserAsync(post, culture, ct);

        // The AMP page is /amp followed by the post's address, while the tenant's AMP is on.
        var ampLink = !amp && settings.Amp && SiteAddress.IsSitePath(post.CanonicalPath)
            ? urls.Absolute(language, "/" + SiteAddress.Amp + SiteAddress.Encode(post.CanonicalPath!))
            : null;
        // The site's header, footer and theme; a design may be made to stand without them (Site:PostFrame).
        var alternates = Alternates(post, urls);
        var frame = amp || !options.CurrentValue.PostFrame ? null : await FrameAsync(request, settings, language, alternates, ct);
        string html;
        string? csp = null;
        JsonObject? ownArticle = null;
        // The tenant's widgets of the post's page (fail open): its sidebar and the list after its body.
        var postWidgets = widgets is null ? null
            : await widgets.PageAsync(new WidgetsQuery(WidgetsQuery.Post, language, post.PublicId, SectionOf(post)), ct);
        var perView = false;
        if (await source.GetViewAsync(post.PublicId, culture, view, ct) is { } designedPage)
        {
            var designed = designedPage.Html;
            perView = !amp && designedPage.PerView; // AMP has its own address and does not depend on the device
            // A page for each view: the page asked without a view is the base (mobile) one. Another device asks for its own.
            if (perView && device is SiteView.Tablet or SiteView.Desktop
                && await source.GetViewAsync(post.PublicId, culture, device, ct) is { } own)
                designed = own.Html;
            html = PageInjection.WithAmpLink(designed, ampLink);
            // The lead image holds its place before it loads (no layout shift of the text under it).
            if (!amp) html = PageInjection.WithLeadImageSpace(html);
        }
        else
        {
            // The site's own page has no designed article: its JSON-LD is written from the post's own values.
            ownArticle = JsonLdPage.Article(post, DefaultTemplate.TitleOf(post), canonical, culture, to => urls.Absolute(language, to));
            // The tenant's template of posts without a design (fail open: the built-in page). The AMP page keeps one column.
            var layout = amp || templates is null ? null : await templates.PageAsync(TemplateKinds.Post, language, ct);
            var rows = layout is null ? null : await ArrangeAsync(layout, settings, language, 1, 0, ListDisplay(), [], ct, exclude: post.PublicId);
            html = template.Post(post, culture, amp, canonical, ampLink, alternates, postWidgets, rows, ListStylesheets(), framed: frame is not null);
            csp = amp ? DefaultTemplate.AmpCsp
                // A template's lists have pictures, as on the list pages.
                : chooser is null ? rows is null ? DefaultTemplate.PageCsp : DefaultTemplate.ListCsp : FormatScript.PageCsp(chooser.Beacon is { } beacon ? new Uri(beacon) : null);
        }

        html = PageInjection.LocalizeKeywordLinks(html, settings.TagPrefix, settings.LanguageOf(language));
        var text = SiteText.For(culture);
        var (shown, written, section) = await PostCrumbsAsync(post, language, canonical, urls, ct);
        var category = section is null ? null : await CategoryAsync(post, section, language, written[1].Url!, html, ct);
        var authors = await AuthorsAsync(post, language, urls, ct);
        // One JSON-LD script in the head, web page and AMP page alike: the designed article, the trail (Home › Section › Post;
        // its section is the article's section) and the publisher with the publication's logo, as one @graph.
        var publisher = PublisherInfo.Of(urls.Origin(null), await seo.ProfileAsync(settings, language, ct), fallbackName: null);
        html = JsonLdPage.Apply(html, new PostJsonLd(written, category, post.PublishedAt, publisher, language, ownArticle)
        {
            Authors = authors,
            Concepts = JsonLdConcept.Of(post, language, slug => settings.TagPrefix is null ? null
                : urls.Absolute(language, ListPath(settings, SiteListKind.Concept, language, slug)))
        });
        // AMP pages allow no inline style: no visible trail or ribbon there.
        if (!amp) html = PageInjection.AtBodyStart(html, PageInjection.Breadcrumbs(shown, text));
        // A corrected post says so, under the header of the page (the body is the one that was corrected).
        if (!amp && post.CorrectedAt is { } correctedAt) html = PageInjection.AtBodyStart(html, PageInjection.CorrectionNote(text, correctedAt));
        // A match report shows its match and a link to the tournament (fail open: the page is as it was without the module).
        if (!amp && await MatchCardAsync(post, language, ct) is { Length: > 0 } matchCard) html = PageInjection.AtBodyStart(html, matchCard);
        if (frame is not null) html = PageInjection.AtBodyStart(PageInjection.InHead(html, SiteFrame.Style), frame.Header());
        if (!settings.Indexable)
        {
            html = PageInjection.InHead(html, PageInjection.NoIndexMeta);
            if (!amp) html = PageInjection.AtBodyStart(html, PageInjection.Ribbon(text));
        }
        if (chooser is not null) html = FormatScript.Inject(html, chooser);
        // MudTail's player where a display asks for it. The site's own page allows no script unless its policy says so.
        var video = !amp && VideoScript.Needed(html);
        var slider = !amp && SliderScript.Needed(html);
        if (video) html = VideoScript.Inject(html);
        if (slider) html = SliderScript.Inject(html);
        if ((video || slider) && csp is not null) csp = FormatScript.PageCsp(chooser?.Beacon is { } scriptBeacon ? new Uri(scriptBeacon) : null);
        // A designed page gets the list after its body unless it lists related posts itself; its layout is the design's, so
        // there is no sidebar there. (The site's own page holds its widgets already.)
        // A design that holds a post.after-body marker has placed that list itself: the default one is not added as well.
        if (ownArticle is null)
        {
            if (postWidgets?.Html(WidgetAreas.PostAfterBody) is { } afterBody && !PageInjection.HasRelatedList(html)
                && !WidgetMarkers.Has(html, WidgetAreas.PostAfterBody))
                html = PageInjection.AtBodyEnd(html, afterBody);
            // The design's widget-area markers get their areas' widgets, or go (no widgets, the module down: the page stays valid).
            html = WidgetMarkers.Apply(html, postWidgets, amp);
        }
        if (frame is not null) html = PageInjection.AtBodyEnd(html, frame.Footer());
        // Display ads last, on the web page only; without them (no Ads Server, ads off, a failure) the page is unchanged.
        // A designed page may hold ad markers (the design's Ad slot blocks): the Ads Server is asked for those slots too, and
        // the markers become placeholders or go; a page with none takes today's path with nothing added.
        var marked = !amp && AdsMarkers.Has(html);
        if (!amp && ads is not null
            && await ads.PageAsync(new AdsPageQuery(post.PublicId, SectionOf(post), language, marked ? AdsMarkers.Placed(html) : null)
                { Tags = AdsPageQuery.Clean(PageInjection.KeywordTags(html, settings.TagPrefix)) }, ct) is { Page: { } adsPage })
        {
            // Designed pages carry no policy; the site's own page gets GPT's nonce-based one, with a nonce of this response
            // on each of its scripts. A new nonce each time changes the body, so these pages get no 304 (pages are sent with
            // max-age=0 and revalidated anyway).
            var nonce = csp is null ? null : AdsInjection.NewNonce();
            // Ads in its videos: the players' ad plan and report, and the viewer's consent answer.
            if (video) html = VideoAds.Apply(html, SectionOf(post), language, post.PublicId, canonical);
            html = AdsInjection.Apply(html, adsPage, designed: ownArticle is null, options.CurrentValue.Ads.PluginUrl, nonce);
            if (nonce is not null) csp = AdsInjection.Csp(chooser?.Beacon is { } adsBeacon ? new Uri(adsBeacon) : null, nonce, adsPage.PbsOrigin);
            foreach (var rejected in adsPage.Rejected ?? [])
                log.LogInformation("The Ads Server did not accept the ad slot {Place} of post {PublicId}: {Reason}", rejected.Place, post.PublicId, rejected.Reason);
        }
        else if (marked) html = AdsMarkers.Strip(html); // no ads for this page: no marker stays for crawlers
        return new SiteResponse(200, SiteResponse.Html, html, SiteCaching.Page, ContentSecurityPolicy: csp, VariesByView: perView);
    }

    /// <summary>
    /// The card of the match a post reports, when Tournament pages are on and the post is at an address under the report prefix;
    /// empty otherwise, when the Tournament module does not know the post, and when it cannot answer.
    /// </summary>
    private async Task<string> MatchCardAsync(SitePost post, string language, CancellationToken ct)
    {
        if (tournaments is null || options.CurrentValue.Tournaments is not { Enabled: true, ReportPrefix.Length: > 0 } o
            || !string.Equals(post.UrlPrefix, o.ReportPrefix, StringComparison.Ordinal)) return "";
        try
        {
            if (await tournaments.GetReportMatchAsync(post.PublicId, language, ct) is not { } match) return "";
            return PageInjection.MatchCard(match.Home, match.Away, match.HomeScore, match.AwayScore, match.TournamentName,
                SiteAddress.Encode($"/{language}/{o.Prefix}/{match.TournamentId}"));
        }
        catch (Sources.SiteSourceException e)
        {
            log.LogWarning(e, "The match of report {PublicId} could not be read; the page is shown without it.", post.PublicId);
            return "";
        }
    }

    /// <summary>The post in each of its languages, then <c>x-default</c> (its own language's), when it has more than one.</summary>
    private static IReadOnlyList<Alternate>? Alternates(SitePost post, SiteUrls urls)
    {
        var addresses = post.Addresses.Where(a => SiteAddress.IsCulture(a.Culture) && SiteAddress.IsSitePath(a.Path))
            .GroupBy(a => a.Culture!.ToLowerInvariant()).Select(g => g.First()).ToList();
        if (addresses.Count < 2) return null;
        return [.. addresses.Select(a => new Alternate(a.Culture!.ToLowerInvariant(), urls.Absolute(a.Culture!.ToLowerInvariant(), SiteAddress.Encode(a.Path)))),
            new Alternate(Alternate.Default, urls.Absolute(addresses[0].Culture!.ToLowerInvariant(), SiteAddress.Encode(addresses[0].Path)))];
    }

    /// <summary>
    /// Home › Section › Post: the section is the post's category's Taxonomies term, named and addressed as its list in the
    /// language gives it. Without one (or when the list cannot be read) the trail is Home › Post.
    /// </summary>
    private async Task<(IReadOnlyList<Crumb> Shown, IReadOnlyList<Crumb> Written, SiteSubject? Section)> PostCrumbsAsync(SitePost post, string language,
        string canonical, SiteUrls urls, CancellationToken ct)
    {
        var text = SiteText.For(language);
        var home = SiteUrls.Home(language);
        List<Crumb> shown = [new(text.Home, home)];
        List<Crumb> written = [new(text.Home, urls.Absolute(language, home))];
        SiteSubject? filedUnder = null;
        if (SectionOf(post) is { } term)
        {
            try
            {
                if (await source.ListAsync(new SiteListQuery(language, SiteListKind.Term, term, PageSize: 1), ct) is { Subject: { } section }
                    && SiteAddress.Segments(section.Slug) is [_])
                {
                    var sectionPath = SiteAddress.Encode($"/{language}/{section.Slug}");
                    shown.Add(new Crumb(section.Name, sectionPath));
                    written.Add(new Crumb(section.Name, urls.Absolute(language, sectionPath)));
                    filedUnder = section;
                }
            }
            catch (SiteSourceException e)
            {
                log.LogWarning(e, "The section of post {PublicId} could not be read for its breadcrumbs", post.PublicId);
            }
        }
        var title = DefaultTemplate.TitleOf(post);
        shown.Add(new Crumb(title));
        written.Add(new Crumb(title, canonical));
        return (shown, written, filedUnder);
    }

    /// <summary>
    /// The post's section for its JSON-LD. A design may have written the section's name in another of the post's languages;
    /// those names are read only when it wrote one that is not this page's.
    /// </summary>
    private async Task<JsonLdCategory> CategoryAsync(SitePost post, SiteSubject section, string language, string url, string html, CancellationToken ct)
    {
        List<string> names = [section.Name];
        if (html.Contains("\"articleSection\"", StringComparison.Ordinal))
        {
            var others = post.Addresses.Select(a => a.Culture).Append(post.OriginalLanguage).OfType<string>()
                .Where(l => SiteAddress.IsCulture(l) && !l.Equals(language, StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxLookups);
            var found = await Task.WhenAll(others.Select(l => SubjectAsync(l, SiteListKind.Term, SectionOf(post)!, post, ct)));
            names.AddRange(found.OfType<SiteSubject>().Select(s => s.Name));
        }
        return new JsonLdCategory(section.Name, url, section.Description, names);
    }

    /// <summary>The most authors, or languages of a section's name, one page asks for.</summary>
    private const int MaxLookups = 5;

    /// <summary>The post's authors for its JSON-LD, each with what their page says of them (nothing more than the name when it cannot be read).</summary>
    private async Task<IReadOnlyList<JsonLdAuthor>> AuthorsAsync(SitePost post, string language, SiteUrls urls, CancellationToken ct) =>
        await Task.WhenAll(post.Authors.Select(async (author, i) =>
        {
            var profile = author.Slug is { } slug && i < MaxLookups ? await SubjectAsync(language, SiteListKind.Author, slug, post, ct) : null;
            return new JsonLdAuthor(author.Name, AuthorPath(author, language) is { } path ? urls.Absolute(language, path) : null,
                profile?.Description, profile?.Image,
                [.. (profile?.SameAs ?? []).Concat(profile?.Links?.Select(l => l.Url) ?? []).Distinct(StringComparer.Ordinal)]);
        }));

    /// <summary>What a list is about, without its posts; null when there is none or it cannot be read.</summary>
    private async Task<SiteSubject?> SubjectAsync(string language, SiteListKind kind, string subject, SitePost post, CancellationToken ct)
    {
        try { return (await source.ListAsync(new SiteListQuery(language, kind, subject, PageSize: 1), ct))?.Subject; }
        catch (SiteSourceException e)
        {
            log.LogWarning(e, "The {Kind} {Subject} of post {PublicId} could not be read for its JSON-LD", kind, subject, post.PublicId);
            return null;
        }
    }

    /// <summary>The Taxonomies term of the post's section, as the source names it, else read from its category id.</summary>
    private static string? SectionOf(SitePost post) => post.CategoryTerm ?? SectionTerm(post.CategoryId);

    /// <summary>
    /// The Taxonomies term of a Content category id, as Module.Seo reads it: the number after the last <c>-</c> of
    /// <c>{pressId}-{termId}</c>; another id (a category made before terms) is tried as a term slug.
    /// </summary>
    public static string? SectionTerm(string? categoryId)
    {
        if (string.IsNullOrWhiteSpace(categoryId)) return null;
        var id = categoryId.Trim();
        var dash = id.LastIndexOf('-');
        var tail = dash >= 0 ? id[(dash + 1)..] : id;
        var term = tail.Length > 0 && tail.All(char.IsAsciiDigit) ? tail : id;
        return SiteAddress.Segments(term) is [_] ? term : null;
    }

    /// <summary>
    /// What the page's format chooser is told, or null when the site has it off. The beacon only in the measure mode;
    /// the script still sends nothing without the reader's consent.
    /// </summary>
    private async Task<FormatScript.Config?> ChooserAsync(SitePost post, string culture, CancellationToken ct)
    {
        var settings = await formats.GetAsync(ct);
        if (!settings.IsOn) return null;
        var beacon = settings.Consent == SiteFormats.Measure ? options.CurrentValue.Formats.Beacon()?.AbsoluteUri : null;
        return new FormatScript.Config(settings.Consent, settings.Exploration, settings.Allowed, beacon, post.PublicId, culture,
            PostFeatures.Of(post));
    }

    private async Task<bool> IsGoneAsync(string publicId, CancellationToken ct)
    {
        try { return await state.IsGoneAsync(publicId, ct); }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            throw new SiteSourceException("The site's publication records could not be read.", e);
        }
    }

    // ---- answers ------------------------------------------------------------------------------------------------------

    private static SiteResponse Redirect(string location) =>
        new(301, null, "", SiteCaching.Revalidate, Location: location);

    /// <summary>Before any host or language redirect: the file belongs to the exact host it was asked on.</summary>
    private async Task<SiteResponse> AppLinkAsync(SiteRequest request, CancellationToken ct)
    {
        var missing = new SiteResponse(404, "application/json", "{}", SiteCaching.Revalidate);
        if (appLinks is null || request.Host is not { Length: > 0 } host) return missing;
        var file = await appLinks.GetAsync(WithoutPort(host), request.Path[".well-known/".Length..], ct);
        return file switch
        {
            null or { Status: 404 } => missing,
            { Status: 200 } => new SiteResponse(200, file.ContentType ?? "application/json", file.Body, SiteCaching.Page,
                CacheControl: file.CacheControl),
            _ => throw new SiteSourceException($"The Readers service answered {file.Status} for /{request.Path}.")
        };
    }

    /// <summary>
    /// <c>/ads.txt</c> and <c>/app-ads.txt</c>: the tenant's Ads Server's ads.txt, with its own <c>Cache-Control</c>; 404 without
    /// the Ads Server. Before any host redirect: each host serves it.
    /// </summary>
    private async Task<SiteResponse> AdsTxtAsync(SiteRequest request, string? lang, CancellationToken ct)
    {
        var file = ads is null ? null : await ads.AdsTxtAsync(ct);
        return file is { Status: 200 }
            ? new SiteResponse(200, file.ContentType ?? "text/plain; charset=utf-8", file.Body, SiteCaching.Page, CacheControl: file.CacheControl)
            : NotFound(request, lang);
    }

    /// <summary>
    /// A newsletter page (only asked for while <see cref="Audience.AudienceOptions.Enabled"/>). Without the Audience service: 404. The sign-up form
    /// shows the service's own consent texts, so what a reader agrees to is what the service records; a service that fails is 503.
    /// The pages are never cached or indexed, and have a policy of their own with a nonce.
    /// </summary>
    private async Task<SiteResponse> AudienceAsync(SiteRequest request, string? lang, SiteSettings settings, AudiencePage page, CancellationToken ct)
    {
        var o = options.CurrentValue.Audience;
        var culture = ErrorCulture(request, lang);
        var language = SiteText.DirectionOf(culture) == "rtl" && culture.StartsWith("ar", StringComparison.OrdinalIgnoreCase) ? "ar" : "en";
        AudienceWording? wording = null;
        if (page == AudiencePage.Signup)
        {
            wording = await audience!.GetWordingAsync(language, ct);
            if (wording is null) return NotFound(request, lang);
        }
        var token = AudiencePages.IsToken(request.Token) ? request.Token : null;
        var nonce = AudiencePages.NewNonce();
        var home = SiteUrls.Home(settings.LanguageOf(language) ?? settings.DefaultLanguage);
        var html = AudiencePages.Render(page, language, request.SiteName ?? request.Host ?? "", home, nonce, o, wording, token);
        return new SiteResponse(200, SiteResponse.Html, html, SiteCaching.Never, ContentSecurityPolicy: AudiencePages.Csp(nonce),
            VariesByLanguage: true, NoIndex: true);
    }

    /// <summary><c>/{lang}/tournaments</c>, <c>/{lang}/tournaments/{id}</c> and <c>/{lang}/tournaments/{id}/teams/{teamId}</c> and <c>/{lang}/tournaments/{id}/matches/{number}</c>, from the Tournament module.</summary>
    private async Task<SiteResponse> TournamentAsync(SiteRequest request, string? lang, SiteSettings settings, TournamentsOptions o, string language,
        string[] segments, bool trailing, CancellationToken ct)
    {
        var rest = segments[2..];
        var home = SiteUrls.Home(language);
        var list = SiteAddress.Encode($"/{language}/{o.Prefix}");
        var digits = o.ArabicDigits && TournamentPages.IsArabic(language);
        // The language in its own letters and no trailing slash: /EN/tournaments/ → /en/tournaments.
        if (segments[0] != language || trailing)
            return Redirect(SiteAddress.Encode("/" + string.Join('/', new[] { language }.Concat(segments[1..]))) + PageQuery(request.Page));
        var frame = await FrameAsync(request, settings, language, null, ct);
        SiteResponse Page(string html) => new(200, SiteResponse.Html, frame.Around(html), SiteCaching.Revalidate, ContentSecurityPolicy: TournamentPages.Csp, VariesByLanguage: true);

        switch (rest)
        {
            case []:
            {
                var page = int.TryParse(request.Page, out var p) && p is >= 1 and <= MaxPage ? p : 1;
                var answer = await tournaments!.ListAsync(language, page, ct);
                if (answer is null || (answer.Items.Count == 0 && page > 1)) return NotFound(request, lang);
                var next = page * answer.PageSize < answer.Total ? $"{list}?page={page + 1}" : null;
                var previous = page > 1 ? (page == 2 ? list : $"{list}?page={page - 1}") : null;
                return Page(TournamentPages.List(language, answer, home, list, next, previous));
            }
            case [var id] when int.TryParse(id, out var tournamentId) && tournamentId > 0:
            {
                var view = await tournaments!.GetAsync(tournamentId, language, digits, ct);
                if (view is null) return NotFound(request, lang);
                var canonical = $"{list}/{tournamentId}";
                return Page(TournamentPages.Tournament(language, view, home, list, canonical, team => $"{canonical}/teams/{team}", request.BaseUrl, number => $"{canonical}/matches/{number}"));
            }
            case [var id, "teams", var teamSegment] when int.TryParse(id, out var tournamentId) && int.TryParse(teamSegment, out var teamId) && tournamentId > 0 && teamId > 0:
            {
                var team = await tournaments!.GetTeamAsync(tournamentId, teamId, language, digits, ct);
                var view = team is null ? null : await tournaments.GetAsync(tournamentId, language, digits, ct);
                if (team is null || view is null) return NotFound(request, lang);
                var tournamentHref = $"{list}/{tournamentId}";
                return Page(TournamentPages.Team(language, team, view.Name, home, list, tournamentHref, $"{tournamentHref}/teams/{teamId}", request.BaseUrl, view.Sport));
            }
            case [var id, "matches", var numberSegment] when int.TryParse(id, out var tournamentId) && int.TryParse(numberSegment, out var number) && tournamentId > 0 && number > 0:
            {
                var match = await tournaments!.GetMatchAsync(tournamentId, number, language, digits, ct);
                if (match is null) return NotFound(request, lang);
                var tournamentHref = $"{list}/{tournamentId}";
                var sport = (await tournaments.GetAsync(tournamentId, language, digits, ct))?.Sport;
                return Page(TournamentPages.Match(language, match, home, list, tournamentHref, $"{tournamentHref}/matches/{number}", request.BaseUrl, sport));
            }
            default:
                return NotFound(request, lang);
        }
    }

    /// <summary>The enabled module pages whose folder is <paramref name="prefix"/> (matched ignoring case), if any.</summary>
    private ModulePages.ModulePagesOptions? ModulePagesAt(string prefix) =>
        options.CurrentValue.ModulePages.Values.FirstOrDefault(o => o.Enabled && o.Prefix.Length > 0 && o.Api.Length > 0
            && string.Equals(o.Prefix, prefix, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// <c>/{lang}/{prefix}[/…]</c> from a module's pages endpoint (<see cref="ModulePages.ModulePagesOptions"/>): the module owns what is
    /// inside the page, Site the address, the frame, the head and the caching. Never cached (the module's data may change at once);
    /// a module that fails is 503, a page it does not have 404.
    /// </summary>
    private async Task<SiteResponse> ModulePageAsync(SiteRequest request, string? lang, SiteSettings settings, ModulePages.ModulePagesOptions o, string language,
        string[] segments, bool trailing, CancellationToken ct)
    {
        var folder = SiteAddress.Encode($"/{language}/{o.Prefix.ToLowerInvariant()}");
        // The language in its own letters, the prefix in lower case and no trailing slash: /EN/Properties/ → /en/properties.
        if (segments[0] != language || segments[1] != o.Prefix.ToLowerInvariant() || trailing)
            return Redirect(SiteAddress.Encode("/" + string.Join('/', new[] { language, o.Prefix.ToLowerInvariant() }.Concat(segments[2..]))) + (request.Query is { Length: > 0 } q ? "?" + q : ""));
        var query = ModuleQuery(request.Query);
        if (query.Length > ModulePages.ModulePage.MaxQuery) return NotFound(request, lang);
        var page = int.TryParse(request.Page, out var p) && p is >= 1 and <= MaxPage ? p : 1;
        var path = string.Join('/', segments[2..]);
        var answer = await modulePages!.GetAsync(o, language, folder, path, query, page, ct);
        if (answer is null) return NotFound(request, lang);
        var section = answer.Section ?? (o.Titles.TryGetValue(language, out var title) ? title : o.Titles.TryGetValue("en", out var english) ? english : o.Prefix);
        var requestPath = folder + (path.Length > 0 ? "/" + string.Join('/', segments[2..].Select(Uri.EscapeDataString)) : "");
        var html = ModulePages.ModulePageHtml.Render(language, answer, section, SiteUrls.Home(language), folder, requestPath, request.BaseUrl);
        html = (await FrameAsync(request, settings, language, null, ct)).Around(html);
        return new SiteResponse(200, SiteResponse.Html, html, SiteCaching.Revalidate, ContentSecurityPolicy: ModulePages.ModulePageHtml.Csp,
            VariesByLanguage: true, NoIndex: answer.NoIndex);
    }

    /// <summary>
    /// A form posted to <c>/{language}/{prefix}/…</c> of a module with <see cref="ModulePages.ModulePagesOptions.AcceptForms"/>: the module
    /// answers the page to show (a thank-you, or the form again with what to fix). Never cached, never indexed; a module that fails is 503,
    /// an address it does not have, or a module that does not accept forms, 404. The caller has checked that the post came from the site's own pages.
    /// </summary>
    public async Task<SiteResponse> PostAsync(SiteRequest request, IReadOnlyDictionary<string, string> fields, CancellationToken ct)
    {
        var lang = SiteAddress.IsCulture(request.Lang) ? request.Lang : null;
        try
        {
            var settings = _settings = await seo.SettingsAsync(ct);
            var segments = request.Path.Length == 0 || request.Path.EndsWith('/') ? null : SiteAddress.Segments(request.Path);
            if (modulePages is null || segments is null || segments.Length < 3 || settings.LanguageOf(segments[0]) is not { } language
                || ModulePagesAt(segments[1]) is not { AcceptForms: true } o
                || segments[0] != language || segments[1] != o.Prefix.ToLowerInvariant())
                return NotFound(request, lang);
            var folder = SiteAddress.Encode($"/{language}/{o.Prefix.ToLowerInvariant()}");
            var answer = await modulePages.PostAsync(o, language, folder, string.Join('/', segments[2..]), fields, ct);
            if (answer is null) return NotFound(request, lang);
            var section = answer.Section ?? (o.Titles.TryGetValue(language, out var title) ? title : o.Titles.TryGetValue("en", out var english) ? english : o.Prefix);
            var requestPath = folder + "/" + string.Join('/', segments[2..].Select(Uri.EscapeDataString));
            var html = ModulePages.ModulePageHtml.Render(language, answer, section, SiteUrls.Home(language), folder, requestPath, request.BaseUrl);
            html = (await FrameAsync(request, settings, language, null, ct)).Around(html);
            return Branded(new SiteResponse(answer.Status, SiteResponse.Html, html, SiteCaching.Never, ContentSecurityPolicy: ModulePages.ModulePageHtml.Csp,
                VariesByLanguage: true, NoIndex: true));
        }
        catch (SiteSourceException e)
        {
            log.LogWarning(e, "The module could not answer the post to /{Path}", request.Path);
            var text = SiteText.For(ErrorCulture(request, lang));
            return Message(503, text, text.UnavailableTitle, text.UnavailableText, SiteCaching.Never);
        }
    }

    /// <summary>The query string without the parameters Site itself uses (<c>lang</c>, <c>page</c>).</summary>
    private static string ModuleQuery(string? query) =>
        string.Join('&', (query ?? "").Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(part => !part.StartsWith("lang=", StringComparison.OrdinalIgnoreCase) && !part.StartsWith("page=", StringComparison.OrdinalIgnoreCase)));

    private SiteResponse NotFound(SiteRequest request, string? lang)
    {
        var text = SiteText.For(ErrorCulture(request, lang));
        return Message(404, text, text.NotFoundTitle, text.NotFoundText, SiteCaching.Revalidate);
    }

    private SiteResponse Gone(SiteRequest request, string? lang, string? reason = null)
    {
        var text = SiteText.For(ErrorCulture(request, lang));
        return Message(410, text, text.GoneTitle, text.GoneBecause(reason), SiteCaching.Revalidate);
    }

    private SiteResponse Message(int status, SiteText text, string title, string message, SiteCaching caching) =>
        new(status, SiteResponse.Html, template.Message(text.Culture, title, message), caching,
            ContentSecurityPolicy: DefaultTemplate.PageCsp, VariesByLanguage: true);

    /// <summary><c>?lang=</c>, else the language folder, else the browser's first language, else the default one.</summary>
    private string ErrorCulture(SiteRequest request, string? lang)
    {
        if (lang is null && _settings?.LanguageOf(request.Path.Split('/', 2)[0]) is { } folder) return folder;
        var preferred = request.AcceptLanguage?.Split(',', 2)[0].Split(';', 2)[0].Trim();
        return lang ?? (SiteAddress.IsCulture(preferred) ? preferred! : options.CurrentValue.DefaultCulture ?? "en");
    }
}
