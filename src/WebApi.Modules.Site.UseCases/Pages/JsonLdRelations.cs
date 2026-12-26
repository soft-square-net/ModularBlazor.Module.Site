using System.Text.Json.Nodes;

namespace soft.square.net.WebApi.Modules.Site.UseCases.Pages;

/// <summary>An author of the post as its JSON-LD names them: their page, and what it says of them.</summary>
public sealed record JsonLdAuthor(string Name, string? Url, string? Description, string? Image, IReadOnlyList<string> SameAs);

/// <summary>The section the post is filed under, in the page's language.</summary>
/// <param name="Url">The section page's full address: the <c>@id</c> that page gives itself.</param>
/// <param name="KnownAs">Its names in the post's languages: how a name the design wrote is recognized.</param>
public sealed record JsonLdCategory(string Name, string Url, string? Description, IReadOnlyList<string> KnownAs);

/// <summary>
/// The post's authors and section in its JSON-LD. As with <see cref="JsonLdConcepts"/>, what the design wrote stays and gets
/// only what it lacks, but a section's name in another language becomes the page's.
/// </summary>
internal static class JsonLdRelations
{
    /// <summary>Each of <c>author</c> that is one of the post's authors gets their page, photo, biography and profiles; without any, the post's.</summary>
    public static void Authors(JsonObject work, IReadOnlyList<JsonLdAuthor> authors)
    {
        if (authors.Count == 0) return;
        if (JsonLdPage.Empty(work["author"]))
        {
            work["author"] = new JsonArray([.. authors.Select(a => (JsonNode)Complete(new JsonObject { ["@type"] = "Person", ["name"] = a.Name }, a))]);
            return;
        }
        if (work["author"] is JsonArray list)
            for (var i = 0; i < list.Count; i++)
            {
                if (Written(list[i], authors) is { } whole && !ReferenceEquals(whole, list[i])) list[i] = whole;
            }
        else if (Written(work["author"], authors) is { } one && !ReferenceEquals(one, work["author"])) work["author"] = one;
    }

    /// <summary>An article's <c>articleSection</c>: the section's name where there is none, and in the page's language.</summary>
    public static void Section(JsonObject article, JsonLdCategory category)
    {
        if (JsonLdPage.Empty(article["articleSection"]) || Is(article["articleSection"], category)) article["articleSection"] = category.Name;
        else if (article["articleSection"] is JsonArray names)
            for (var i = 0; i < names.Count; i++)
                if (Is(names[i], category)) names[i] = category.Name;
    }

    /// <summary><c>isPartOf</c> the section's page, on any kind of post.</summary>
    public static void Category(JsonObject work, JsonLdCategory category)
    {
        var page = new JsonObject { ["@type"] = "CollectionPage", ["@id"] = category.Url, ["url"] = category.Url, ["name"] = category.Name };
        if (category.Description is { Length: > 0 } description) page["description"] = description;
        switch (work["isPartOf"])
        {
            case JsonArray parts:
                parts.Add((JsonNode)page);
                break;
            case { } part when !JsonLdPage.Empty(part):
                work["isPartOf"] = new JsonArray(part.DeepClone(), page);
                break;
            default:
                work["isPartOf"] = page;
                break;
        }
    }

    private static JsonNode? Written(JsonNode? node, IReadOnlyList<JsonLdAuthor> authors)
    {
        var person = node as JsonObject;
        var name = Text(person is null ? node : person["name"])?.Trim();
        var url = Text(person?["url"]);
        var author = authors.FirstOrDefault(a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase) || url is not null && a.Url == url);
        return author is null ? node : Complete(person ?? new JsonObject { ["@type"] = "Person", ["name"] = author.Name }, author);
    }

    private static JsonObject Complete(JsonObject person, JsonLdAuthor author)
    {
        if (JsonLdPage.Empty(person["url"]) && author.Url is not null) person["url"] = author.Url;
        if (JsonLdPage.Empty(person["description"]) && author.Description is { Length: > 0 } about) person["description"] = about;
        if (JsonLdPage.Empty(person["image"]) && Uri.TryCreate(author.Image, UriKind.Absolute, out var image) && image.Scheme is "http" or "https")
            person["image"] = author.Image;
        if (JsonLdPage.Empty(person["sameAs"]) && author.SameAs.Count > 0) person["sameAs"] = JsonLdPage.SameAs(author.SameAs);
        return person;
    }

    private static bool Is(JsonNode? node, JsonLdCategory category) =>
        Text(node)?.Trim() is { } name && category.KnownAs.Contains(name, StringComparer.OrdinalIgnoreCase);

    private static string? Text(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var text) ? text : null;
}
