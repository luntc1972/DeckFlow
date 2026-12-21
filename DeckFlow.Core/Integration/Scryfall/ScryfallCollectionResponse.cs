using System.Text.Json.Serialization;

namespace DeckFlow.Core.Integration.Scryfall;

/// <summary>
/// Container for a Scryfall collection lookup response.
/// </summary>
public sealed record ScryfallCollectionResponse(
    List<ScryfallCard> Data,
    [property: JsonPropertyName("not_found")] List<ScryfallCollectionNameIdentifier>? NotFound);
