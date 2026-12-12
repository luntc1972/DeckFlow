using System.Text.Json.Serialization;
using DeckFlow.Core.Agent;

namespace DeckFlow.CLI.Agent;

/// <summary>Spellbook facts for a combo missing one card.</summary>
/// <param name="MissingCard">Card needed to complete the combo.</param>
/// <param name="CardsInDeck">Required cards already in the deck.</param>
/// <param name="Results">Effects produced by the combo.</param>
/// <param name="MissingCardColorIdentity">Color identity of the missing card, if available.</param>
/// <param name="VariantColorIdentity">Color identity of the combo variant, if available.</param>
public sealed record ObservedSpellbookAlmostCombo(
    string MissingCard,
    IReadOnlyList<string> CardsInDeck,
    IReadOnlyList<string> Results,
    IReadOnlyList<string>? MissingCardColorIdentity,
    IReadOnlyList<string>? VariantColorIdentity)
{
    /// <summary>Structured inventory fields supplied by the provider, if available.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AgentComboPath? InventoryDetails { get; init; }
}
