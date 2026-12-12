using System.Text.Json.Serialization;
using DeckFlow.Core.Agent;

namespace DeckFlow.CLI.Agent;

/// <summary>Spellbook facts for an included combo.</summary>
/// <param name="CardNames">Cards required by the combo.</param>
/// <param name="Results">Effects produced by the combo.</param>
/// <param name="Popularity">Reported popularity, if available.</param>
/// <param name="ManaValueNeeded">Reported mana needed, if available.</param>
public sealed record ObservedSpellbookCombo(
    IReadOnlyList<string> CardNames,
    IReadOnlyList<string> Results,
    int? Popularity,
    int? ManaValueNeeded)
{
    /// <summary>Structured inventory fields supplied by the provider, if available.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AgentComboPath? InventoryDetails { get; init; }
}
