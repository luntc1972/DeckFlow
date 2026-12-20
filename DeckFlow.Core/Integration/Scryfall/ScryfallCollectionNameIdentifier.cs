using System.Text.Json.Serialization;

namespace DeckFlow.Core.Integration.Scryfall;

/// <summary>
/// Represents an identifier Scryfall could not resolve from a collection request.
/// </summary>
public sealed record ScryfallCollectionNameIdentifier(
    [property: JsonPropertyName("name")][property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Name = null,
    [property: JsonPropertyName("set")][property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Set = null,
    [property: JsonPropertyName("collector_number")][property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CollectorNumber = null)
{
    /// <summary>
    /// Creates a name identifier.
    /// </summary>
    public static ScryfallCollectionNameIdentifier ForName(string name) => new(Name: name);

    /// <summary>
    /// Creates a printing identifier.
    /// </summary>
    public static ScryfallCollectionNameIdentifier ForPrinting(string set, string collectorNumber) =>
        new(Set: set, CollectorNumber: collectorNumber);

    /// <summary>
    /// Gets the identifier label for unresolved-card diagnostics.
    /// </summary>
    public string Label => Name ?? $"{Set} #{CollectorNumber}";
}
