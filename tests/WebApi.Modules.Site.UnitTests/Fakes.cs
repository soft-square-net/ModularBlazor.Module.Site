using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using soft.square.net.WebApi.Contracts.Indexing;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Site.UseCases.Caching;
using soft.square.net.WebApi.Modules.Site.UseCases.Seo;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Modules.Site.UseCases;
using soft.square.net.WebApi.Modules.Site.UseCases.Ads;
using soft.square.net.WebApi.Modules.Site.UseCases.Events;
using soft.square.net.WebApi.Modules.Site.UseCases.Formats;
using soft.square.net.WebApi.Modules.Site.UseCases.Pages;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;

namespace soft.square.net.WebApi.Modules.Site.UnitTests;

public sealed class Monitor<T>(T value) : IOptionsMonitor<T>
{
    public T CurrentValue { get; } = value;
    public T Get(string? name) => CurrentValue;
    public IDisposable? OnChange(Action<T, string?> listener) => null;
}

/// <summary>A source a test fills: addresses, posts and views. It records what it was asked.</summary>
public sealed class FakeSource : ISiteSource
{
    public Dictionary<(string Path, string? Culture), SiteResolution> Addresses { get; } = [];
    public Dictionary<(string PublicId, string? Culture), SitePost> Posts { get; } = [];
    public Dictionary<(string PublicId, SiteView View), string> Views { get; } = [];
    public Dictionary<(string PublicId, string Format), string> Formats { get; } = [];
    public List<SiteListItem> Items { get; } = [];
    /// <summary>The lists by (language, kind, subject as asked); a missing one is "no such term or concept".</summary>
    public Dictionary<(string Language, SiteListKind Kind, string? Subject), SiteList> Lists { get; } = [];
    public List<string> Calls { get; } = [];
    public Exception? ViewFailure { get; set; }
    public Exception? Failure { get; set; }

    /// <summary>The post kinds with a list page (their lists are in <see cref="Lists"/>, the kind's key as subject).</summary>
    public List<SitePostKind> Kinds { get; } = [];

    public Task<IReadOnlyList<SitePostKind>> ListKindsAsync(CancellationToken ct)
    {
        Record("kinds");
        return Task.FromResult<IReadOnlyList<SitePostKind>>([.. Kinds]);
    }

    public Task<SiteResolution> ResolveAsync(string path, string? culture, CancellationToken ct)
    {
        Record($"resolve {path} {culture}");
        return Task.FromResult(Addresses.GetValueOrDefault((path, culture)) ?? SiteResolution.NotFound);
    }

    public Task<SitePost?> GetPostAsync(string publicId, string? culture, CancellationToken ct)
    {
        Record($"post {publicId} {culture}");
        return Task.FromResult(Posts.GetValueOrDefault((publicId, culture)));
    }

    /// <summary>The posts whose design has a page for each view (the renderer's <c>X-Design-Outputs</c> is not <c>responsive</c>).</summary>
    public HashSet<string> PerView { get; } = [];

    public Task<SiteDesignPage?> GetViewAsync(string publicId, string culture, SiteView view, CancellationToken ct)
    {
        Record($"{view} {publicId} {culture}");
        if (ViewFailure is not null) throw ViewFailure;
        return Task.FromResult(Views.TryGetValue((publicId, view), out var html) ? new SiteDesignPage(html, PerView.Contains(publicId)) : null);
    }

    public Task<string?> GetFormatAsync(string publicId, string culture, string format, CancellationToken ct)
    {
        Record($"format {publicId} {culture} {format}");
        return Task.FromResult(Formats.GetValueOrDefault((publicId, format)));
    }

    public Task<SiteListPage> ListPublishedAsync(int page, int pageSize, CancellationToken ct)
    {
        Record($"list {page} {pageSize}");
        return Task.FromResult(new SiteListPage(Items.Count, [.. Items.Skip((page - 1) * pageSize).Take(pageSize)]));
    }

    public Task<SiteList?> ListAsync(SiteListQuery query, CancellationToken ct)
    {
        Record($"lists {query.Language} {query.Kind} {query.Subject} {query.Page} {query.PageSize} {query.Display}");
        if (!Lists.TryGetValue((query.Language, query.Kind, query.Subject), out var list)) return Task.FromResult<SiteList?>(null);
        var items = list.Items.Skip((query.Page - 1) * query.PageSize).Take(query.PageSize).ToList();
        return Task.FromResult<SiteList?>(list with { Page = query.Page, PageSize = query.PageSize, Total = list.Items.Count, Items = items });
    }

    /// <summary>A post found at its address (in its language), as Content answers.</summary>
    public SitePost Publish(SitePost post, string? culture = null)
    {
        Posts[(post.PublicId, culture)] = post;
        Addresses[(post.CanonicalPath!, culture)] = new SiteResolution(SiteAddressStatus.Found, post.PublicId, Culture: culture, Post: post);
        return post;
    }

    private void Record(string call)
    {
        Calls.Add(call.TrimEnd());
        if (Failure is not null) throw Failure;
    }
}

/// <summary>Module.Seo as a test sets it: null settings is "not active for the tenant". It records what it was asked.</summary>
public sealed class FakeSeo : ISiteSeo
{
    public SeoSettings? Settings { get; set; } = Samples.SeoSettings();
    public List<SeoRedirect> Redirects { get; } = [];
    public Dictionary<string, SeoFile> Files { get; } = [];
    public Func<SeoHeadQuery, SeoHead?> Head { get; set; } = Samples.Head;
    /// <summary>profile.json by language; none: Module.Seo has no profile answer.</summary>
    public Dictionary<string, SeoProfile> Profiles { get; } = [];
    public Exception? Failure { get; set; }
    public List<string> Calls { get; } = [];

    public Task<SeoSettings?> GetSettingsAsync(CancellationToken ct) => Answer("settings", () => Settings);

    public Task<IReadOnlyList<SeoRedirect>> GetRedirectsAsync(CancellationToken ct) =>
        Answer<IReadOnlyList<SeoRedirect>>("redirects", () => Settings is null ? [] : [.. Redirects]);

    public Task<SeoHead?> GetHeadAsync(SeoHeadQuery query, CancellationToken ct) =>
        Answer($"head {query.Page} {query.Language} {query.PageNumber} {query.Name} {query.Concept}", () => Settings is null ? null : Head(query));

    public Task<SeoProfile?> GetProfileAsync(string language, CancellationToken ct) =>
        Answer($"profile {language}", () => Settings is null ? null : Profiles.GetValueOrDefault(language));

    public Task<SeoFile?> GetFileAsync(string path, CancellationToken ct) =>
        Answer($"file {path}", () => Settings is null ? null : Files.GetValueOrDefault(path) ?? new SeoFile(404, null, "", null));

    private Task<T> Answer<T>(string call, Func<T> value)
    {
        Calls.Add(call.TrimEnd());
        return Failure is null ? Task.FromResult(value()) : throw Failure;
    }
}

/// <summary>The Ads Server as a test sets it: null <see cref="Page"/> is "not active for the tenant". It records what it was asked.</summary>
public sealed class FakeAds : IAdsSource
{
    public AdsPage? Page { get; set; }
    public AdsFile? AdsTxt { get; set; }
    public Exception? Failure { get; set; }
    public List<AdsPageQuery> Queries { get; } = [];
    public int AdsTxtCalls { get; private set; }
    public AdsReply? Reply { get; set; }
    public List<AdsForward> Forwards { get; } = [];

    public Task<AdsReply?> ForwardAsync(AdsForward request, CancellationToken ct)
    {
        Forwards.Add(request);
        return Failure is null ? Task.FromResult(Reply) : throw Failure;
    }

    public Task<AdsPage?> GetPageAsync(AdsPageQuery query, CancellationToken ct)
    {
        Queries.Add(query);
        return Failure is null ? Task.FromResult(Page) : throw Failure;
    }

    public Task<AdsFile?> GetAdsTxtAsync(CancellationToken ct)
    {
        AdsTxtCalls++;
        return Failure is null ? Task.FromResult(AdsTxt) : throw Failure;
    }
}

/// <summary>The Audience service as a test sets it: null <see cref="Wording"/> is "no such service".</summary>
public sealed class FakeAudience : soft.square.net.WebApi.Modules.Site.UseCases.Audience.IAudienceSource
{
    public soft.square.net.WebApi.Modules.Site.UseCases.Audience.AudienceWording? Wording { get; set; } =
        new("v-test", "en", "Send me the newsletter.", "Use my email as an anonymous ad ID.");
    public Exception? Failure { get; set; }
    public List<string> WordingLanguages { get; } = [];

    public Task<soft.square.net.WebApi.Modules.Site.UseCases.Audience.AudienceWording?> GetWordingAsync(string language, CancellationToken ct)
    {
        WordingLanguages.Add(language);
        return Failure is null ? Task.FromResult(Wording is null ? null : Wording with { Language = language }) : throw Failure;
    }

    public Task<soft.square.net.WebApi.Modules.Site.UseCases.Audience.AudienceReply?> ForwardAsync(
        soft.square.net.WebApi.Modules.Site.UseCases.Audience.AudienceForward request, CancellationToken ct) =>
        Task.FromResult<soft.square.net.WebApi.Modules.Site.UseCases.Audience.AudienceReply?>(null);
}

public sealed class TestTenant(string id = "acme") : ITenantContext
{
    public TenantInfo? Tenant { get; } = new(id, "Acme News", TenantStatus.Active, ["news.example"], "", "");
    public string? ResolvedBy => "host";
}

public sealed class Indexing(bool indexable) : IEnvironmentIndexing
{
    public bool Indexable { get; } = indexable;
}

public sealed class FakeState : ISiteState
{
    public HashSet<string> Gone { get; } = [];
    public Guid Stamp { get; set; }
    public Exception? Failure { get; set; }
    public int Reads { get; private set; }

    public Task<Guid> ReadAsync(CancellationToken ct)
    {
        Reads++;
        return Failure is null ? Task.FromResult(Stamp) : throw Failure;
    }

    public Task RenewStampAsync(CancellationToken ct)
    {
        Stamp = Guid.NewGuid();
        return Task.CompletedTask;
    }

    public Task RecordAsync(string publicId, int version, bool gone, DateTimeOffset at, CancellationToken ct)
    {
        if (gone) Gone.Add(publicId);
        else Gone.Remove(publicId);
        return Task.CompletedTask;
    }

    public Task<bool> IsGoneAsync(string publicId, CancellationToken ct) =>
        Failure is null ? Task.FromResult(Gone.Contains(publicId)) : throw Failure;

    public SiteFormats? Formats { get; set; }
    public DateTimeOffset FormatsAt { get; private set; }

    public Task<SiteFormats?> FormatsAsync(CancellationToken ct) => Failure is null ? Task.FromResult(Formats) : throw Failure;

    public Task<bool> SetFormatsAsync(SiteFormats formats, DateTimeOffset at, CancellationToken ct)
    {
        if (Formats is not null && at <= FormatsAt) return Task.FromResult(false);
        (Formats, FormatsAt) = (formats, at);
        return Task.FromResult(true);
    }
}

/// <summary>Format settings a test sets.</summary>
public sealed class FixedFormats(SiteFormats formats) : ISiteFormats
{
    public SiteFormats Value { get; set; } = formats;

    public Task<SiteFormats> GetAsync(CancellationToken ct) => Task.FromResult(Value);

    public static FixedFormats Off => new(SiteFormats.Of(SiteFormats.Off, 0, []));
}

public static class Samples
{
    /// <summary>The post with its address in each language, its own first.</summary>
    public static SitePost WithAddresses(this SitePost post, params (string Culture, string Path)[] addresses) =>
        post with { Addresses = [.. addresses.Select(a => new SiteLink(a.Culture, a.Path))] };

    public static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value, JsonSerializerOptions.Web);

    public static SitePost Post(string publicId = "p1", string title = "A headline", string? path = "/news/a-headline",
        string? language = null, object? document = null, string? body = null) =>
        new(publicId, title, new DateTimeOffset(2026, 11, 28, 10, 30, 0, TimeSpan.Zero),
            Json(document ?? new { schemaId = "post.news", content = new { headline = title, description = "In short." }, children = Array.Empty<object>() }),
            language, path is null ? null : path[1..path.LastIndexOf('/')], path, [], body);

    /// <summary>
    /// The pages; reader formats are off unless a test gives its settings. Module.Seo is active with
    /// <see cref="SeoSettings"/> unless a test gives its own (null settings: not active); the environment may be indexed.
    /// Without options, the cache is off, so every answer is read.
    /// </summary>
    public static SitePages Pages(FakeSource source, FakeState? state = null, SiteOptions? options = null, ISiteFormats? formats = null,
        FakeSeo? seo = null, bool indexable = true, SiteCache? cache = null, TimeProvider? clock = null, IAppLinkFiles? appLinks = null,
        IAdsSource? ads = null, AdsMemory? adsMemory = null, soft.square.net.WebApi.Modules.Site.UseCases.Audience.IAudienceSource? audience = null,
        soft.square.net.WebApi.Modules.Site.UseCases.Widgets.IWidgetsSource? widgets = null, soft.square.net.WebApi.Modules.Site.UseCases.Widgets.WidgetsMemory? widgetsMemory = null,
        soft.square.net.WebApi.Modules.Site.UseCases.Templates.ISiteTemplatesSource? templates = null, soft.square.net.WebApi.Modules.Site.UseCases.Templates.TemplatesMemory? templatesMemory = null,
        soft.square.net.WebApi.Modules.Site.UseCases.Tournaments.ITournamentsSource? tournaments = null,
        soft.square.net.WebApi.Modules.Site.UseCases.ModulePages.IModulePagesSource? modulePages = null,
        soft.square.net.WebApi.Modules.Site.UseCases.Brand.ISiteBrand? brand = null)
    {
        options ??= new SiteOptions { CacheSeconds = 0 };
        state ??= new FakeState();
        var monitor = new Monitor<SiteOptions>(options);
        clock ??= new TestClock();
        var services = new ServiceCollection().AddSingleton<IEnvironmentIndexing>(new Indexing(indexable)).BuildServiceProvider();
        var reader = new SiteSeoReader(seo ?? new FakeSeo(), cache ?? new SiteCache(monitor, clock, NullLogger<SiteCache>.Instance),
            state, new TestTenant(), monitor, services, new SeoMemory(), clock, NullLogger<SiteSeoReader>.Instance);
        return new(source, state, new DefaultTemplate(new RichTextSanitizer()), monitor, NullLogger<SitePages>.Instance,
            formats ?? FixedFormats.Off, reader, appLinks,
            ads is null ? null : new SiteAds(ads, cache ?? new SiteCache(monitor, clock, NullLogger<SiteCache>.Instance), new TestTenant(),
                monitor, adsMemory ?? new AdsMemory(), clock, NullLogger<SiteAds>.Instance), audience,
            widgets is null ? null : new soft.square.net.WebApi.Modules.Site.UseCases.Widgets.SiteWidgets(widgets,
                cache ?? new SiteCache(monitor, clock, NullLogger<SiteCache>.Instance), state, new TestTenant(), monitor,
                widgetsMemory ?? new soft.square.net.WebApi.Modules.Site.UseCases.Widgets.WidgetsMemory(), clock,
                NullLogger<soft.square.net.WebApi.Modules.Site.UseCases.Widgets.SiteWidgets>.Instance),
            templates is null ? null : new soft.square.net.WebApi.Modules.Site.UseCases.Templates.SiteTemplates(templates,
                cache ?? new SiteCache(monitor, clock, NullLogger<SiteCache>.Instance), state, new TestTenant(), monitor,
                templatesMemory ?? new soft.square.net.WebApi.Modules.Site.UseCases.Templates.TemplatesMemory(), clock, NullLogger<soft.square.net.WebApi.Modules.Site.UseCases.Templates.SiteTemplates>.Instance),
            tournaments, modulePages, brand);
    }

    /// <summary>Module.Seo's settings of a site in Arabic and English on one host, AMP off, tag pages at /tags.</summary>
    public static SeoSettings SeoSettings(bool amp = false, bool indexable = true, string? primaryHost = "news.example",
        Dictionary<string, string>? hosts = null, int version = 7, bool llmsTxt = false) =>
        new(version, indexable, amp, primaryHost, hosts ?? (primaryHost is null ? [] : new() { ["ar"] = primaryHost, ["en"] = primaryHost }),
            ["ar", "en"], "/tags", 3, llmsTxt);

    /// <summary>head.json as Module.Seo answers it for a publication named "Daily" ("اليومية" in Arabic).</summary>
    public static SeoHead? Head(SeoHeadQuery query)
    {
        var arabic = query.Language == "ar";
        var site = arabic ? "اليومية" : "Daily";
        var page = query.PageNumber > 1 ? (arabic ? $" – صفحة {query.PageNumber}" : $" – page {query.PageNumber}") : "";
        return query.Page == SeoHeadQuery.Home
            ? new SeoHead(site + page, arabic ? "أخبار اليوم" : "Today's news", false)
            : new SeoHead($"{query.Name}{page} – {site}", query.Description, query.Concept == "thin", query.Concept == "thin" ? "thin" : null);
    }

    /// <summary>A list as Content answers it, with each item's HTML in the card display.</summary>
    public static SiteList List(string language, int posts, SiteSubject? subject = null)
    {
        var items = Enumerable.Range(1, posts).Select(n => new SiteListEntry($"p{n}", language == "ar" ? $"خبر {n}" : $"Story {n}",
            language == "ar" ? $"ملخص {n}" : $"Summary {n}", $"/{language}/news/story-{n}",
            new DateTimeOffset(2026, 12, 4, 8, 0, 0, TimeSpan.Zero).AddHours(-n),
            $"<article class=\"df-card\" data-df-display=\"card\"><h2><a href=\"https://news.example/{language}/news/story-{n}\">{(language == "ar" ? "خبر" : "Story")} {n}</a></h2></article>")).ToList();
        return new SiteList(language, 1, 20, items.Count, subject, items);
    }
}

/// <summary>The Widgets module's answers, set by the test.</summary>
public sealed class FakeWidgets : soft.square.net.WebApi.Modules.Site.UseCases.Widgets.IWidgetsSource
{
    public soft.square.net.WebApi.Modules.Site.UseCases.Widgets.WidgetsPage? Page { get; set; }
    public Exception? Failure { get; set; }
    public List<soft.square.net.WebApi.Modules.Site.UseCases.Widgets.WidgetsQuery> Queries { get; } = [];

    public Task<soft.square.net.WebApi.Modules.Site.UseCases.Widgets.WidgetsPage?> GetPageAsync(
        soft.square.net.WebApi.Modules.Site.UseCases.Widgets.WidgetsQuery query, CancellationToken ct)
    {
        Queries.Add(query);
        return Failure is null ? Task.FromResult(Page) : throw Failure;
    }
}

/// <summary>The SiteTemplates module's answers, set by the test, by page kind.</summary>
public sealed class FakeTemplates : soft.square.net.WebApi.Modules.Site.UseCases.Templates.ISiteTemplatesSource
{
    public Dictionary<string, soft.square.net.WebApi.Modules.Site.UseCases.Templates.PageLayout> Pages { get; } = [];
    public Exception? Failure { get; set; }
    public List<string> Queries { get; } = [];

    /// <summary>The main menu; null: the module has none.</summary>
    public soft.square.net.WebApi.Modules.Site.UseCases.Templates.SiteMenu? Menu { get; set; }

    public Exception? MenuFailure { get; set; }

    public Task<soft.square.net.WebApi.Modules.Site.UseCases.Templates.SiteMenu?> GetMenuAsync(string language, CancellationToken ct)
    {
        if ((MenuFailure ?? Failure) is { } failure) throw failure;
        return Task.FromResult<soft.square.net.WebApi.Modules.Site.UseCases.Templates.SiteMenu?>(Menu ?? soft.square.net.WebApi.Modules.Site.UseCases.Templates.SiteMenu.None);
    }

    public Task<soft.square.net.WebApi.Modules.Site.UseCases.Templates.PageLayout?> GetPageAsync(string kind, string language, CancellationToken ct)
    {
        Queries.Add($"{kind} {language}");
        if (Failure is not null) throw Failure;
        return Task.FromResult<soft.square.net.WebApi.Modules.Site.UseCases.Templates.PageLayout?>(Pages.GetValueOrDefault(kind) ?? soft.square.net.WebApi.Modules.Site.UseCases.Templates.PageLayout.None);
    }
}
