using System.Text.Json.Nodes;
using soft.square.net.WebApi.Modules.Site.UseCases.Sources;

namespace soft.square.net.WebApi.Modules.Site.UseCases.Pages;

/// <summary>A concept of the post as its JSON-LD names it, in the page's language.</summary>
/// <param name="Name">Its name in the page's language.</param>
/// <param name="AlternateNames">Its other names in that language.</param>
/// <param name="Url">Its tag page's full address; null when the site has no tag pages.</param>
/// <param name="KnownAs">Every name it has in any language: how a name the design wrote is recognized.</param>
/// <param name="Roles">Where the post names it: <c>keywords</c>, <c>about</c>, <c>mentions</c>.</param>
public sealed record JsonLdConcept(string Name, IReadOnlyList<string> AlternateNames, string? Url, IReadOnlyList<string> SameAs,
    IReadOnlyList<string> KnownAs, IReadOnlyList<string> Roles)
{
    /// <summary>The post's concepts that have a name, for a page in <paramref name="language"/>: named in it, else in the
    /// post's own language, else in the first they have.</summary>
    /// <param name="url">A concept's slug as its tag page's full address; null: no tag pages.</param>
    public static IReadOnlyList<JsonLdConcept> Of(SitePost post, string language, Func<string, string?> url) =>
        [.. post.Concepts.Where(c => c.Names.Count > 0).Select(c =>
        {
            var shown = In(c, language) ?? In(c, post.OriginalLanguage) ?? c.Names[0];
            return new JsonLdConcept(shown.Name, shown.Alternates, url(c.Slug), c.SameAs,
                [.. c.Names.SelectMany(n => n.Alternates.Prepend(n.Name))], c.Roles);
        })];

    private static SiteConceptNames? In(SiteConcept concept, string? language) =>
        concept.Names.FirstOrDefault(n => string.Equals(n.Language, language, StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// The post's concepts in its JSON-LD: each of <c>keywords</c> a <c>DefinedTerm</c>, each of <c>about</c> and
/// <c>mentions</c> a <c>Thing</c>, with its name, other names, tag page and <c>sameAs</c>. What the design wrote stays: a
/// name that is one of the post's concepts becomes that concept's object, an object gets what it lacks, any other value
/// keeps its place; concepts the design left out follow, in the post's order.
/// </summary>
internal static class JsonLdConcepts
{
    private static readonly char[] Commas = [',', '،'];

    public static void Complete(JsonObject work, IReadOnlyList<JsonLdConcept> concepts)
    {
        Fill(work, "keywords", "DefinedTerm", concepts);
        Fill(work, "about", "Thing", concepts);
        Fill(work, "mentions", "Thing", concepts);
    }

    private static void Fill(JsonObject work, string property, string type, IReadOnlyList<JsonLdConcept> concepts)
    {
        var missing = concepts.Where(c => c.Roles.Contains(property)).ToList();
        if (missing.Count == 0) return;
        var values = new List<JsonNode>();
        foreach (var value in Values(work[property], property == "keywords", missing))
        {
            var name = value switch
            {
                JsonObject o => Text(o["name"]),
                _ => Text(value)
            };
            if (name is null || missing.FirstOrDefault(c => c.KnownAs.Contains(name.Trim(), StringComparer.OrdinalIgnoreCase)) is not { } concept)
            {
                values.Add(value.DeepClone());
                continue;
            }
            missing.Remove(concept);
            values.Add(value is JsonObject own ? Complete(own.DeepClone().AsObject(), concept) : Node(type, concept));
        }
        values.AddRange(missing.Select(c => Node(type, c)));
        // One subject stays one object, as the designs write it; keywords are always a list.
        work[property] = values.Count == 1 && property != "keywords" && work[property] is not JsonArray ? values[0] : new JsonArray([.. values]);
    }

    /// <summary>The values the design wrote; a text of keywords with commas is a list, unless it is itself a concept's name.</summary>
    private static IEnumerable<JsonNode> Values(JsonNode? node, bool words, IReadOnlyList<JsonLdConcept> concepts)
    {
        if (node is JsonArray list) return list.OfType<JsonNode>();
        if (words && Text(node) is { } text && text.IndexOfAny(Commas) >= 0
            && !concepts.Any(c => c.KnownAs.Contains(text.Trim(), StringComparer.OrdinalIgnoreCase)))
            return text.Split(Commas, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(w => (JsonNode)JsonValue.Create(w)!);
        return node is null || Text(node) is { } blank && string.IsNullOrWhiteSpace(blank) ? [] : [node];
    }

    private static JsonObject Node(string type, JsonLdConcept concept) =>
        Complete(new JsonObject { ["@type"] = type, ["name"] = concept.Name }, concept);

    private static JsonObject Complete(JsonObject node, JsonLdConcept concept)
    {
        if (node["alternateName"] is null && concept.AlternateNames.Count > 0) node["alternateName"] = Texts(concept.AlternateNames);
        if (node["url"] is null && concept.Url is not null) node["url"] = concept.Url;
        if (node["sameAs"] is null && concept.SameAs.Count > 0) node["sameAs"] = Texts(concept.SameAs);
        return node;
    }

    private static JsonArray Texts(IReadOnlyList<string> texts) => new([.. texts.Select(t => (JsonNode)JsonValue.Create(t)!)]);

    private static string? Text(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var text) ? text : null;
}
