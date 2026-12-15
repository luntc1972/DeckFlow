using DeckFlow.Core.Bracket;

namespace DeckFlow.Web.Services.Bracket;

internal static class SpellbookTwoCardCombos
{
    /// <summary>
    /// Selects included combos that need exactly two named cards and zero template pieces.
    /// A null result indicates that combo detection was unavailable.
    /// </summary>
    internal static IReadOnlyList<TwoCardCombo>? Select(CommanderSpellbookResult? result)
    {
        var included = result?.AllIncludedCombos ?? result?.IncludedCombos;
        return included?.Where(combo => combo.CardNames.Count == 2 && combo.TemplateRequirementCount == 0)
            .Select(combo => new TwoCardCombo(combo.CardNames, combo.Results))
            .ToList();
    }
}
