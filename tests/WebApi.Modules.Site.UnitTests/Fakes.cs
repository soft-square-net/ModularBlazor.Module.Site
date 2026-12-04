using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Modules.Site.UseCases;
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
    public List<string> Calls { get; } = [];
    public Exception? ViewFailure { get; set; }
    public Exception? Failure { get; set; }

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

    public Task<string?> GetViewAsync(string publicId, string culture, SiteView view, CancellationToken ct)
    {
        Record($"{view} {publicId} {culture}");
        return ViewFailure is null ? Task.FromResult(Views.GetValueOrDefault((publicId, view))) : throw ViewFailure;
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
    public static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value, JsonSerializerOptions.Web);

    public static SitePost Post(string publicId = "p1", string title = "A headline", string? path = "/news/a-headline",
        string? language = null, object? document = null, string? body = null) =>
        new(publicId, title, new DateTimeOffset(2026, 11, 28, 10, 30, 0, TimeSpan.Zero),
            Json(document ?? new { schemaId = "post.news", content = new { headline = title, description = "In short." }, children = Array.Empty<object>() }),
            language, path is null ? null : path[1..path.LastIndexOf('/')], path, [], body);

    /// <summary>The pages; reader formats are off unless a test gives its settings.</summary>
    public static SitePages Pages(FakeSource source, FakeState? state = null, SiteOptions? options = null, ISiteFormats? formats = null) =>
        new(source, state ?? new FakeState(), new DefaultTemplate(new RichTextSanitizer()),
            new Monitor<SiteOptions>(options ?? new SiteOptions()), NullLogger<SitePages>.Instance, formats ?? FixedFormats.Off);
}
