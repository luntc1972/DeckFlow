using System.Text.Json.Serialization;

namespace DeckFlow.Core.Analysis.Packets;

/// <summary>
/// A single weak-slot entry in the deck-analysis response: the card the AI flagged plus the reason it's considered weak.
/// </summary>
public sealed class WeakSlot
{
    /// <summary>
    /// Card name for the slot the prompt considers weak.
    /// </summary>
    [JsonPropertyName("card")]
    public string Card { get; init; } = string.Empty;

    /// <summary>
    /// Reason the prompt flagged this card as a weak slot.
    /// </summary>
    [JsonPropertyName("reason")]
    public string Reason { get; init; } = string.Empty;
}
