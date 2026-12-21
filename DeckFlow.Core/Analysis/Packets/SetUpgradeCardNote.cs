using System.Text.Json.Serialization;

namespace DeckFlow.Core.Analysis.Packets;

/// <summary>
/// A single card + reason annotation used for the trap and speculative-test lists in each set's set-upgrade entry.
/// </summary>
public sealed class SetUpgradeCardNote
{
    /// <summary>
    /// Card receiving the trap or speculative-test annotation.
    /// </summary>
    [JsonPropertyName("card")]
    public string Card { get; init; } = string.Empty;

    /// <summary>
    /// Reason the prompt assigned this annotation to the card.
    /// </summary>
    [JsonPropertyName("reason")]
    public string Reason { get; init; } = string.Empty;
}
