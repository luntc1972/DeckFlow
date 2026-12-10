namespace DeckFlow.Studio.Services;

public static class PublishedArtifactFilter
{
    public static IReadOnlyList<PublishedArtifactSummary> Apply(
        IEnumerable<PublishedArtifactSummary> items, IEnumerable<(string Dimension, string Value)> selectedTags, string? query)
    {
        var tags = selectedTags.ToArray();
        var terms = (query ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return items.Where(item => tags.All(tag => GetTags(item, tag.Dimension).Contains(tag.Value, StringComparer.OrdinalIgnoreCase))
            && terms.All(term => item.SearchText.Contains(term, StringComparison.OrdinalIgnoreCase))).ToArray();
    }

    public static IReadOnlyList<string> GetTags(PublishedArtifactSummary item, string dimension) => dimension.ToLowerInvariant() switch
    {
        "archetype" => item.Archetype,
        "bracket" => item.Bracket,
        "card_category" => item.CardCategory,
        _ => [],
    };
}
