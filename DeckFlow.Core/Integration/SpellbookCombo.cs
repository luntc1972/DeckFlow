using System.Text.Json.Serialization;
using DeckFlow.Core.Agent;

namespace DeckFlow.Core.Integration;

/// <summary>
/// A single confirmed or almost-confirmed combo from Commander Spellbook.
/// </summary>
public sealed record SpellbookCombo(
    IReadOnlyList<string> CardNames,
    IReadOnlyList<string> Results,
    string Instructions,
    int? Popularity = null,
    int? ManaValueNeeded = null)
{
    /// <summary>Structured inventory facts for agent observations.</summary>
    [JsonIgnore]
    public AgentComboPath? InventoryDetails { get; init; }

    internal IReadOnlyList<SpellbookTemplateRequirement> TemplateRequirements { get; init; } = [];
    /// <summary>Total quantity of unnamed template pieces the combo also needs (Spellbook <c>requires[]</c>).</summary>
    public int TemplateRequirementCount => TemplateRequirements.Sum(requirement => requirement.Quantity);
    internal bool HasTemplatePieces => TemplateRequirementCount > 0;
}
