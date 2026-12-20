using DeckFlow.Core.Bracket;
using DeckFlow.Core.Integration;

namespace DeckFlow.Web.Services.Bracket;

internal static class SpellbookTwoCardCombos
{
    /// <summary>
    /// Selects included combos that need exactly two named cards and zero template pieces.
    /// A null result indicates that combo detection was unavailable.
    /// </summary>
    internal static IReadOnlyList<TwoCardCombo>? Select(CommanderSpellbookResult? result)
    {
        return result?.TwoCardCombos ?? result?.IncludedCombos
            .Select(CreateIfTwoCard)
            .OfType<TwoCardCombo>()
            .ToList();
    }

    internal static TwoCardCombo? CreateIfTwoCard(SpellbookCombo combo) =>
        combo.CardNames.Count == 2 && !combo.HasTemplatePieces
            ? new TwoCardCombo(combo.CardNames, combo.Results)
            : null;
}
