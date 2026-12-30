using System.Text.Json.Serialization;

namespace DeckFlow.Core.Integration.Scryfall;

/// <summary>
/// Represents one face of a multi-faced Scryfall card payload, such as a double-faced, split, or adventure card.
/// </summary>
public sealed record ScryfallCardFace(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("mana_cost")] string? ManaCost,
    [property: JsonPropertyName("type_line")] string? TypeLine,
    [property: JsonPropertyName("oracle_text")] string? OracleText,
    [property: JsonPropertyName("power")] string? Power,
    [property: JsonPropertyName("toughness")] string? Toughness,
    [property: JsonPropertyName("loyalty")] string? Loyalty = null);
