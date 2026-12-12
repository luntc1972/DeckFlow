namespace DeckFlow.CLI.Agent;

/// <summary>Spellbook combo facts and deck context admitted to the session.</summary>
/// <param name="IncludedCombos">Complete combos found in the submitted deck.</param>
/// <param name="AlmostIncludedCombos">Combos missing one card.</param>
/// <param name="DeckEntries">Entries associated with this observation.</param>
public sealed record ObservedSpellbook(
    IReadOnlyList<ObservedSpellbookCombo> IncludedCombos,
    IReadOnlyList<ObservedSpellbookAlmostCombo> AlmostIncludedCombos,
    IReadOnlyList<ObservedDeckEntry> DeckEntries);
