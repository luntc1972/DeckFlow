using System.Text.Json.Serialization;

namespace DeckFlow.Core.Analysis.Packets;

/// <summary>
/// A single top-add recommendation: which card to add, the reason it earns a slot, the card it should replace, and the reason for the cut.
/// </summary>
public sealed class SetUpgradeTopAdd
{
    /// <summary>
    /// Card from the evaluated set that the prompt recommends adding.
    /// </summary>
    [JsonPropertyName("card")]
    public string Card { get; init; } = string.Empty;

    /// <summary>
    /// Full rules (oracle) text of the recommended card, echoed verbatim from the set packet so the
    /// results page can show what the card does without a second lookup. The page prefers the exact
    /// packet text when available and falls back to this AI-supplied value. Empty when neither is present.
    /// </summary>
    [JsonPropertyName("card_text")]
    public string CardText { get; init; } = string.Empty;

    /// <summary>
    /// Reason the card earns a recommended slot in the deck.
    /// </summary>
    [JsonPropertyName("reason")]
    public string Reason { get; init; } = string.Empty;

    /// <summary>
    /// Existing card the prompt recommends cutting for this add.
    /// </summary>
    [JsonPropertyName("suggested_cut")]
    public string SuggestedCut { get; init; } = string.Empty;

    /// <summary>
    /// Reason the suggested cut is weaker than the proposed add.
    /// </summary>
    [JsonPropertyName("cut_reason")]
    public string CutReason { get; init; } = string.Empty;
}
