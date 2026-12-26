using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Manabase;

namespace DeckFlow.Web.Services.Goldfish;

/// <summary>A resolved and profiled deck for one side of a swap test.</summary>
/// <param name="Id">Display identifier for the deck.</param>
/// <param name="Swaps">Swaps with resolved card names.</param>
/// <param name="Entries">Ordered deck entries before profiling.</param>
/// <param name="Deck">Profiled deck with supported combos.</param>
/// <param name="SkippedCombos">Unsupported combos whose pieces are in the deck.</param>
public sealed record PreparedVariant(string Id, IReadOnlyList<CardSwap> Swaps, IReadOnlyList<DeckCardEntry> Entries,
    GoldfishDeck Deck, IReadOnlyList<GoldfishSkippedCombo> SkippedCombos);
