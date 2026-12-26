using DeckFlow.Core.Goldfish;

namespace DeckFlow.Web.Services.Goldfish;

/// <summary>A profiled Commander deck ready for simulation.</summary>
/// <param name="Deck">The deck with code-read cards and recognized combos.</param>
/// <param name="Warnings">Import, card resolution, and combo lookup notices.</param>
/// <param name="SkippedCombos">The Spellbook combos excluded from the simulation and their reasons.</param>
public sealed record GoldfishPreparedDeck(GoldfishDeck Deck, IReadOnlyList<string> Warnings, IReadOnlyList<GoldfishSkippedCombo> SkippedCombos);
