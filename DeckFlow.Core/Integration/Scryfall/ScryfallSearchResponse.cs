using System.Text.Json.Serialization;

namespace DeckFlow.Core.Integration.Scryfall;

/// <summary>
/// Container for a Scryfall card search response.
/// </summary>
public sealed record ScryfallSearchResponse(
    List<ScryfallCard> Data,
    [property: JsonPropertyName("has_more")] bool HasMore = false,
    [property: JsonPropertyName("next_page")] string? NextPage = null);
