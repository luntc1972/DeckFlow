using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Goldfish.Swaps;

namespace DeckFlow.Web.Services.Goldfish;

/// <summary>The shared measurements and answers for a set of prepared swaps.</summary>
/// <param name="HeadlineTurn">The turn used to compare win rates.</param>
/// <param name="OpponentDelay">The selected opponent delay, if one was found.</param>
/// <param name="Interaction">The current deck's interaction summary.</param>
/// <param name="Variants">The swap reports in input order.</param>
public sealed record SwapTestReport(int HeadlineTurn, int? OpponentDelay, InteractionSummary Interaction,
    IReadOnlyList<SwapTestVariantReport> Variants)
{
    /// <summary>Digest of the effective card rule selection.</summary>
    public string CardRulesHash { get; init; } = GoldfishCardRules.Default.Hash;
}
