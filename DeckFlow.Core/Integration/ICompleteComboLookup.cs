using DeckFlow.Core.Models;

namespace DeckFlow.Core.Integration;

/// <summary>Looks up all available Commander Spellbook combo pages for a deck.</summary>
public interface ICompleteComboLookup
{
    /// <summary>
    /// Returns the complete lookup, or null when it cannot be completed.
    /// Entry names must be official Scryfall names. This lookup does not resolve them.
    /// Combos that need more than one copy of a card are not checked.
    /// </summary>
    Task<CommanderSpellbookResult?> FindAllCombosAsync(
        IReadOnlyList<DeckEntry> entries, CancellationToken cancellationToken = default);
}
