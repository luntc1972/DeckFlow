using DeckFlow.Core.Commander;
using DeckFlow.Core.Knowledge;

namespace DeckFlow.Studio.Services;

/// <summary>Builds ordered tag counts from the current filtered artifact result.</summary>
public static class PublishedArtifactFacets
{
    private static readonly string[] BracketOrder = CommanderRuleset.LoadEmbedded().Tiers
        .Select(tier => tier.Name)
        .Append(ContentTagVocabulary.Cedh)
        .ToArray();

    /// <summary>Returns all catalog tags, including tags absent from the current result, with live artifact counts.</summary>
    /// <param name="catalog">Complete catalog supplying the available tag vocabulary.</param>
    /// <param name="filtered">Current result after applying all selected tags and search terms.</param>
    /// <param name="dimension">Tag dimension to count and order.</param>
    /// <returns>Ordered tags with the number of current artifacts carrying each tag.</returns>
    public static IReadOnlyList<(string Value, int Count)> GetCounts(
        IEnumerable<PublishedArtifactSummary> catalog, IEnumerable<PublishedArtifactSummary> filtered, string dimension)
    {
        var counts = filtered
            .SelectMany(item => PublishedArtifactFilter.GetTags(item, dimension).Distinct(StringComparer.OrdinalIgnoreCase))
            .GroupBy(value => value, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.OrdinalIgnoreCase);
        return catalog.SelectMany(item => PublishedArtifactFilter.GetTags(item, dimension))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(value => dimension.Equals("bracket", StringComparison.OrdinalIgnoreCase) ? BracketRank(value) : 0)
            .ThenBy(value => value, StringComparer.OrdinalIgnoreCase)
            .Select(value => (value, counts.GetValueOrDefault(value)))
            .ToArray();
    }

    private static int BracketRank(string value)
    {
        var index = Array.FindIndex(BracketOrder, bracket => bracket.Equals(value, StringComparison.OrdinalIgnoreCase));
        return index < 0 ? BracketOrder.Length : index;
    }
}
