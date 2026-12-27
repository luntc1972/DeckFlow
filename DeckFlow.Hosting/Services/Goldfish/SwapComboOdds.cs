using DeckFlow.Core.Goldfish.Swaps;

namespace DeckFlow.Web.Services.Goldfish;

/// <summary>Combo odds and changes in the unsupported combos available to both lists.</summary>
/// <param name="Before">Odds for the current list.</param>
/// <param name="After">Odds for the variant.</param>
/// <param name="CombosAdded">Unsupported combos gained after the swap.</param>
/// <param name="CombosRemoved">Unsupported combos lost after the swap.</param>
public sealed record SwapComboOdds(ComboOddsResult Before, ComboOddsResult After,
    IReadOnlyList<IReadOnlyList<string>> CombosAdded, IReadOnlyList<IReadOnlyList<string>> CombosRemoved);
