using System.Text.Json.Serialization;

namespace DeckFlow.Core.Analysis.Comparison;

/// <summary>
/// Per-deck recommendation buckets produced by the deck-comparison prompt; lists the player profiles or use-cases each deck is recommended for.
/// </summary>
public sealed class DeckComparisonRecommendation
{
    /// <summary>
    /// Player profiles or use-cases where the first deck is the better fit.
    /// </summary>
    [JsonPropertyName("deck_a")]
    public IReadOnlyList<string> DeckA { get; init; } = Array.Empty<string>();

    /// <summary>
    /// Player profiles or use-cases where the second deck is the better fit.
    /// </summary>
    [JsonPropertyName("deck_b")]
    public IReadOnlyList<string> DeckB { get; init; } = Array.Empty<string>();
}
