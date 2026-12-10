using DeckFlow.Core.Knowledge;

namespace DeckFlow.Studio.Services;

/// <summary>Filters published artifacts by tags and search text.</summary>
public static class PublishedArtifactFilter
{
    /// <summary>Returns artifacts matching every selected tag and search term.</summary>
    /// <param name="items">Artifacts to filter.</param>
    /// <param name="selectedTags">Selected tag dimensions and values.</param>
    /// <param name="query">Optional whitespace-separated search terms.</param>
    public static IReadOnlyList<PublishedArtifactSummary> Apply(
        IEnumerable<PublishedArtifactSummary> items, IEnumerable<(string Dimension, string Value)> selectedTags, string? query)
    {
        var tags = selectedTags.ToArray();
        var terms = (query ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return items.Where(item => tags.All(tag => GetTags(item, tag.Dimension).Contains(tag.Value, StringComparer.OrdinalIgnoreCase))
            && terms.All(term => item.SearchText.Contains(term, StringComparison.OrdinalIgnoreCase))).ToArray();
    }

    /// <summary>Returns the tags for the specified dimension, or an empty list for an unknown dimension.</summary>
    /// <param name="item">Artifact whose tags are requested.</param>
    /// <param name="dimension">Tag dimension name.</param>
    public static IReadOnlyList<string> GetTags(PublishedArtifactSummary item, string dimension) => dimension.ToLowerInvariant() switch
    {
        ContentTagDimension.Archetype => item.Archetype,
        ContentTagDimension.Bracket => item.Bracket,
        ContentTagDimension.CardCategory => item.CardCategory,
        _ => [],
    };
}
