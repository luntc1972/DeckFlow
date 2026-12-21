using System.Text.Json.Serialization;

namespace DeckFlow.Core.Analysis.Packets;

/// <summary>
/// One alternate deck version the AI proposed during analysis: its name, the full decklist, and the diff of cards added and cut versus the input deck.
/// </summary>
public sealed class DeckVersion
{
    /// <summary>
    /// Label for the alternate deck version proposed by the prompt.
    /// </summary>
    [JsonPropertyName("version_name")]
    public string VersionName { get; init; } = string.Empty;

    /// <summary>
    /// Full decklist text for the proposed version.
    /// </summary>
    [JsonPropertyName("decklist")]
    public string Decklist { get; init; } = string.Empty;

    /// <summary>
    /// Cards added to reach this proposed version.
    /// </summary>
    [JsonPropertyName("cards_added")]
    public IReadOnlyList<string> CardsAdded { get; init; } = Array.Empty<string>();

    /// <summary>
    /// Cards cut to reach this proposed version.
    /// </summary>
    [JsonPropertyName("cards_cut")]
    public IReadOnlyList<string> CardsCut { get; init; } = Array.Empty<string>();
}
