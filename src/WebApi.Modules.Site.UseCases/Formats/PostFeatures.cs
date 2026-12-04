using System.Text.Json;
using System.Text.RegularExpressions;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;

namespace soft.square.net.WebApi.Modules.Site.UseCases.Formats;

/// <summary>
/// What the page's script weighs a post's formats by, read from the published document: its kind (the root field), how
/// many words it has and how much media. Counted from the document alone (no field definitions), so media are recognized
/// by their blocks' and values' names: <c>image</c>/<c>photo</c>, <c>gallery</c>, <c>video</c>, <c>audio</c>/<c>podcast</c>.
/// </summary>
public sealed partial record PostFeatures(string Kind, int Words, int Images, int Galleries, int Videos, int Audios)
{
    private const int MaxDepth = 12;

    public static PostFeatures Of(SitePost post)
    {
        var counts = new int[5]; // words, images, galleries, videos, audios
        Node(post.Document, counts, 0);
        if (counts[0] == 0) counts[0] = WordsOf(post.Body) + WordsOf(post.Summary);
        var kind = post.Document.ValueKind == JsonValueKind.Object && post.Document.TryGetProperty("schemaId", out var id)
                   && id.ValueKind == JsonValueKind.String ? id.GetString() ?? "" : "";
        return new PostFeatures(kind, counts[0], counts[1], counts[2], counts[3], counts[4]);
    }

    private static void Node(JsonElement node, int[] counts, int depth)
    {
        if (depth > MaxDepth || node.ValueKind != JsonValueKind.Object) return;
        if (node.TryGetProperty("schemaId", out var schema) && schema.ValueKind == JsonValueKind.String && depth > 0)
            Media(schema.GetString() ?? "", 1, counts);
        if (node.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Object)
            foreach (var value in content.EnumerateObject())
                Value(value.Name, value.Value, counts);
        if (node.TryGetProperty("children", out var children) && children.ValueKind == JsonValueKind.Array)
            foreach (var child in children.EnumerateArray())
                Node(child, counts, depth + 1);
    }

    /// <summary>A text counts its words; a value named after a medium counts its items (a list) or one (any other value).</summary>
    private static void Value(string name, JsonElement value, int[] counts)
    {
        var items = value.ValueKind switch
        {
            JsonValueKind.Array => value.GetArrayLength(),
            JsonValueKind.Null or JsonValueKind.Undefined or JsonValueKind.False => 0,
            JsonValueKind.String when string.IsNullOrWhiteSpace(value.GetString()) => 0,
            _ => 1
        };
        if (items > 0 && Media(name, items, counts)) return;
        if (value.ValueKind == JsonValueKind.String && value.GetString() is { } text && text.Contains(' ', StringComparison.Ordinal))
            counts[0] += WordsOf(text);
    }

    private static bool Media(string name, int items, int[] counts)
    {
        var n = name.ToLowerInvariant();
        if (n.Contains("gallery", StringComparison.Ordinal)) { counts[2]++; counts[1] += items; return true; }
        if (n.Contains("video", StringComparison.Ordinal)) { counts[3] += items; return true; }
        if (n.Contains("audio", StringComparison.Ordinal) || n.Contains("podcast", StringComparison.Ordinal)) { counts[4] += items; return true; }
        if (n.Contains("image", StringComparison.Ordinal) || n.Contains("photo", StringComparison.Ordinal)) { counts[1] += items; return true; }
        return false;
    }

    /// <summary>Words of a text, its markup left out.</summary>
    public static int WordsOf(string? text) =>
        string.IsNullOrWhiteSpace(text) ? 0 : Word().Count(Tag().Replace(text, " "));

    [GeneratedRegex(@"<[^>]*>", RegexOptions.None, matchTimeoutMilliseconds: 500)]
    private static partial Regex Tag();

    [GeneratedRegex(@"[\p{L}\p{N}][\p{L}\p{N}\p{M}'’-]*", RegexOptions.None, matchTimeoutMilliseconds: 500)]
    private static partial Regex Word();
}
