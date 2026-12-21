using DeckFlow.Core.Reporting;

namespace DeckFlow.Core.Knowledge;

/// <summary>
/// Represents the outcome of a category suggestion lookup.
/// </summary>
public sealed record CategorySuggestionResult(
    string CardName,
    IReadOnlyList<string> ExactCategories,
    IReadOnlyList<string> InferredCategories,
    IReadOnlyList<string> EdhrecCategories,
    IReadOnlyList<string> TaggerCategories,
    IReadOnlyDictionary<string, int> CategoryDeckCounts,
    CardDeckTotals CardDeckTotals,
    IReadOnlyList<string> UsedSources,
    bool NothingFound)
{
    /// <summary>
    /// Creates an empty result for a card that produced no suggestions from any source.
    /// </summary>
    /// <param name="cardName">Card name that was queried.</param>
    /// <returns>An empty suggestion result.</returns>
    public static CategorySuggestionResult Empty(string cardName) => new(
        cardName,
        Array.Empty<string>(),
        Array.Empty<string>(),
        Array.Empty<string>(),
        Array.Empty<string>(),
        new Dictionary<string, int>(StringComparer.Ordinal),
        CardDeckTotals.Empty,
        Array.Empty<string>(),
        true);
}
