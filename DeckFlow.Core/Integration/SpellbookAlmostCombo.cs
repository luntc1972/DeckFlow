using System.Text.Json.Serialization;
using DeckFlow.Core.Agent;

namespace DeckFlow.Core.Integration;

/// <summary>
/// A combo that is one card away from being complete in the submitted deck.
/// </summary>
public sealed record SpellbookAlmostCombo(
    string MissingCard,
    IReadOnlyList<string> CardsInDeck,
    IReadOnlyList<string> Results,
    string Instructions)
{
    /// <summary>Missing card color identity when supplied by the combo response.</summary>
    public IReadOnlyList<string>? MissingCardColorIdentity { get; init; }

    /// <summary>Color identity of the entire variant when supplied by Spellbook.</summary>
    public IReadOnlyList<string>? VariantColorIdentity { get; init; }

    /// <summary>Structured inventory facts for agent observations.</summary>
    [JsonIgnore]
    public AgentComboPath? InventoryDetails { get; init; }
}
