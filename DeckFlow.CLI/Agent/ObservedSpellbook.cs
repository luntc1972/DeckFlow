using System.Text.Json.Serialization;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Integration;

namespace DeckFlow.CLI.Agent;

/// <summary>Spellbook combo facts and deck context admitted to the session.</summary>
/// <param name="IncludedCombos">Complete combos found in the submitted deck.</param>
/// <param name="AlmostIncludedCombos">Combos missing one card.</param>
/// <param name="DeckEntries">Entries associated with this observation.</param>
public sealed record ObservedSpellbook(
    IReadOnlyList<ObservedSpellbookCombo> IncludedCombos,
    IReadOnlyList<ObservedSpellbookAlmostCombo> AlmostIncludedCombos,
    IReadOnlyList<ObservedDeckEntry> DeckEntries)
{
    /// <summary>Per-list cap metadata, or null when the source supplied no counts.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SpellbookResultTruncation? Truncation { get; init; }
}
