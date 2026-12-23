using System.Text.Json.Serialization;

namespace DeckFlow.Core.Agent;

/// <summary>Reason a sealed package is unsupported.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<AgentSpellbookPackageReason>))]
public enum AgentSpellbookPackageReason
{
    /// <summary>A card has a required quantity above one.</summary>
    QuantityAboveOne,

    /// <summary>The package has required conditions.</summary>
    RequiredConditionsPresent,

    /// <summary>The deck does not contain all package cards in the required zones and quantities.</summary>
    CardsNotInDeck,
}
