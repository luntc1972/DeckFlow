using System.Text.Json.Serialization;
using DeckFlow.Core.Bracket;

namespace DeckFlow.Core.Integration;

/// <summary>
/// The combo lookup result for a deck.
/// </summary>
public sealed record CommanderSpellbookResult(
    IReadOnlyList<SpellbookCombo> IncludedCombos,
    IReadOnlyList<SpellbookAlmostCombo> AlmostIncludedCombos)
{
    /// <summary>Per-list cap metadata. Null by default when no counts are available.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SpellbookResultTruncation? Truncation { get; init; }

    /// <summary>Gets the submission and scan evidence for a proof-mode lookup.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CommanderSpellbookProof? Proof { get; init; }

    /// <summary>
    /// Whether the included array was fully scanned for two-card combos. False when a next page exists.
    /// Null when there is no next page and no included array is available.
    /// </summary>
    internal bool? IncludedComboScanComplete { get; init; }

    /// <summary>Two-card combos selected from all included variants during parsing.</summary>
    internal IReadOnlyList<TwoCardCombo>? TwoCardCombos { get; init; }
}
