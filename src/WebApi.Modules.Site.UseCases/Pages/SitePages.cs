using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Modules.Site.UseCases.Events;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;

namespace soft.square.net.WebApi.Modules.Site.UseCases.Pages;

/// <param name="Path">The site path asked for, decoded, without its leading slash (<c>news/some-slug</c>).</param>
/// <param name="Lang">The <c>?lang=</c> of the request.</param>
/// <param name="AcceptLanguage">The browser's languages; used for error pages only.</param>
/// <param name="BaseUrl">The site's absolute address without a trailing slash, for the sitemap; null when unknown.</param>
public sealed record SiteRequest(string Path, string? Lang = null, string? AcceptLanguage = null, string? BaseUrl = null);

/// <summary>How a browser or a CDN may keep an answer.</summary>
public enum SiteCaching
{
    /// <summary>A page: it may be kept and is checked again (or after <see cref="SiteOptions.BrowserCacheSeconds"/>).</summary>
    Page,
    /// <summary>A redirect or "not here": checked again every time, so an address can come back or move again.</summary>
    Revalidate,
    /// <summary>A failure: not kept at all.</summary>
    Never
}

public sealed record SiteResponse(int Status, string? ContentType, string Body, SiteCaching Caching,
    string? Location = null, string? ContentSecurityPolicy = null, bool VariesByLanguage = false)
{
    public const string Html = "text/html; charset=utf-8";
}

/// <summary>
/// The public site: what each address answers (scoped). It reads through <see cref="ISiteSource"/> only.
/// <list type="bullet">
/// <item><c>/{prefix}/{slug}</c> (the prefix may hold slashes): the post, 301 when it moved, 410 when it was taken down;</item>
/// <item><c>/amp/{publicId}/{slug}</c>: its AMP page; another slug is redirected to the right one;</item>
/// <item><c>/sitemap.xml</c>, <c>/sitemap-{n}.xml</c>, <c>/robots.txt</c>.</item>
/// </list>
/// A source that cannot answer makes a 503, never a 404 and never the default template.
/// </summary>
public sealed class SitePages(ISiteSource source, ISiteState state, DefaultTemplate template,
    IOptionsMonitor<SiteOptions> options, ILogger<SitePages> log)
{
    public async Task<SiteResponse> GetAsync(SiteRequest request, CancellationToken ct)
    {
        var lang = SiteAddress.IsCulture(request.Lang) ? request.Lang : null;
        try
        {
            if (SiteAddress.Segments(request.Path) is not { } segments) return NotFound(request, lang);
            return segments switch
            {
                ["robots.txt"] => Robots(request),
                ["sitemap.xml"] => await SitemapAsync(request, lang, null, ct),
                [var file] when SitemapNumber(file) is { } n => await SitemapAsync(request, lang, n, ct),
                [SiteAddress.Amp, var publicId, var slug] => await AmpAsync(request, lang, publicId, slug, ct),
                { Length: > 1 } => await PostAsync(request, lang, "/" + request.Path, ct),
                _ => NotFound(request, lang)
            };
        }
        catch (SiteSourceException e)
        {
            log.LogWarning(e, "The site could not answer /{Path}", request.Path);
            var text = SiteText.For(ErrorCulture(request, lang));
            return Message(503, text, text.UnavailableTitle, text.UnavailableText, SiteCaching.Never);
        }
    }

    private async Task<SiteResponse> PostAsync(SiteRequest request, string? lang, string path, CancellationToken ct)
    {
        var resolution = await source.ResolveAsync(path, lang, ct);
        switch (resolution.Status)
        {
            case SiteAddressStatus.Gone:
                return Gone(request, lang);
            case SiteAddressStatus.Moved:
                if (!SiteAddress.IsSitePath(resolution.Location))
                    throw new SiteSourceException($"The source answered a move of {path} to '{resolution.Location}', which is not a site path.");
                // A move to the same address would never end.
                return resolution.Location == path ? NotFound(request, lang) : Redirect(SiteAddress.Encode(resolution.Location!) + SiteAddress.Query(lang));
            case SiteAddressStatus.Found when resolution.PublicId is { } publicId:
                var post = resolution.Post ?? await source.GetPostAsync(publicId, lang ?? resolution.Culture, ct);
                // Taken down between the two answers.
                if (post is null) return NotFound(request, lang);
                return await RenderAsync(post, lang, path, SiteView.Page, ct);
            default:
                return NotFound(request, lang);
        }
    }

    private async Task<SiteResponse> AmpAsync(SiteRequest request, string? lang, string publicId, string slug, CancellationToken ct)
    {
        if (!SiteAddress.IsPublicId(publicId)) return NotFound(request, lang);
        var post = await source.GetPostAsync(publicId, lang, ct);
        if (post is null)
            return await IsGoneAsync(publicId, ct) ? Gone(request, lang) : NotFound(request, lang);
        if (!SiteAddress.IsSitePath(post.CanonicalPath)) return NotFound(request, lang);

        // The slug names the language, so ask what is at it under the post's prefix: without a language, the post's
        // canonical address may be another language's than the text it comes with.
        var resolution = post.UrlPrefix is { Length: > 0 } prefix
            ? await source.ResolveAsync($"/{prefix}/{slug}", lang, ct)
            : SiteResolution.NotFound;
        if (resolution.PublicId == publicId && resolution.Status == SiteAddressStatus.Found)
        {
            post = resolution.Post ?? await source.GetPostAsync(publicId, lang ?? resolution.Culture, ct);
            if (post is null || !SiteAddress.IsSitePath(post.CanonicalPath)) return NotFound(request, lang);
        }
        else
        {
            // An earlier slug goes to the one that replaced it, a wrong one to the post's.
            var current = resolution.PublicId == publicId && resolution.Status == SiteAddressStatus.Moved
                          && SiteAddress.IsSitePath(resolution.Location)
                ? resolution.Location!
                : post.CanonicalPath!;
            // Never to itself: the post's own slug is served though nothing resolves at it.
            if (SiteAddress.LastSegment(current) != slug)
                return Redirect(SiteAddress.AmpPath(publicId, current) + SiteAddress.Query(lang));
        }
        return await RenderAsync(post, lang, null, SiteView.Amp, ct);
    }

    /// <summary>The designed view of the post; the default template only when the source says it has none.</summary>
    private async Task<SiteResponse> RenderAsync(SitePost post, string? lang, string? path, SiteView view, CancellationToken ct)
    {
        var culture = SiteText.CultureOf(post.Language, post.Title + " " + post.Summary + " " + post.Body, options.CurrentValue.DefaultCulture);
        if (await source.GetViewAsync(post.PublicId, culture, view, ct) is { } designed)
            return new SiteResponse(200, SiteResponse.Html, designed, SiteCaching.Page);

        var canonicalPath = SiteAddress.IsSitePath(post.CanonicalPath) ? post.CanonicalPath : null;
        // The language stays in the links only when it chose the text and the address does not.
        var query = SiteAddress.Query(lang is not null && string.Equals(lang, post.Language, StringComparison.OrdinalIgnoreCase) ? lang : null);
        var canonical = SiteAddress.Encode(canonicalPath ?? path!) + query;
        var amp = view == SiteView.Amp;
        var ampLink = canonicalPath is null ? null : SiteAddress.AmpPath(post.PublicId, canonicalPath) + query;
        return new SiteResponse(200, SiteResponse.Html, template.Post(post, culture, amp, canonical, ampLink), SiteCaching.Page,
            ContentSecurityPolicy: amp ? DefaultTemplate.AmpCsp : DefaultTemplate.PageCsp);
    }

    private async Task<bool> IsGoneAsync(string publicId, CancellationToken ct)
    {
        try { return await state.IsGoneAsync(publicId, ct); }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            throw new SiteSourceException("The site's publication records could not be read.", e);
        }
    }

    private async Task<SiteResponse> SitemapAsync(SiteRequest request, string? lang, int? file, CancellationToken ct)
    {
        // A sitemap's addresses are absolute.
        if (request.BaseUrl is not { } baseUrl) return NotFound(request, lang);
        var page = await source.ListPublishedAsync(file ?? 1, Sitemaps.PostsPerFile, ct);
        var files = Sitemaps.FileCount(page.Total);
        if (file > files) return NotFound(request, lang);
        var xml = file is null && files > 1 ? Sitemaps.Index(baseUrl, files) : Sitemaps.Urls(baseUrl, page.Items);
        return new SiteResponse(200, "application/xml; charset=utf-8", xml, SiteCaching.Page);
    }

    private static SiteResponse Robots(SiteRequest request) =>
        new(200, "text/plain; charset=utf-8",
            "User-agent: *\nAllow: /\n" + (request.BaseUrl is { } baseUrl ? $"\nSitemap: {baseUrl}/sitemap.xml\n" : ""),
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

    private static SiteResponse Redirect(string location) =>
        new(301, null, "", SiteCaching.Revalidate, Location: location);

    private SiteResponse NotFound(SiteRequest request, string? lang)
    {
        var text = SiteText.For(ErrorCulture(request, lang));
        return Message(404, text, text.NotFoundTitle, text.NotFoundText, SiteCaching.Revalidate);
    }

    private SiteResponse Gone(SiteRequest request, string? lang)
    {
        var text = SiteText.For(ErrorCulture(request, lang));
        return Message(410, text, text.GoneTitle, text.GoneText, SiteCaching.Revalidate);
    }

    private SiteResponse Message(int status, SiteText text, string title, string message, SiteCaching caching) =>
        new(status, SiteResponse.Html, template.Message(text.Culture, title, message), caching,
            ContentSecurityPolicy: DefaultTemplate.PageCsp, VariesByLanguage: true);

    /// <summary><c>?lang=</c>, else the browser's first language, else the default one.</summary>
    private string ErrorCulture(SiteRequest request, string? lang)
    {
        var preferred = request.AcceptLanguage?.Split(',', 2)[0].Split(';', 2)[0].Trim();
        return lang ?? (SiteAddress.IsCulture(preferred) ? preferred! : options.CurrentValue.DefaultCulture ?? "en");
    }
}
