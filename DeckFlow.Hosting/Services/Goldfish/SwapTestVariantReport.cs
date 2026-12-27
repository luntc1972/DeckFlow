using DeckFlow.Core.Goldfish.Swaps;

namespace DeckFlow.Web.Services.Goldfish;

/// <summary>The answer, measurements, and interaction for one prepared variant.</summary>
/// <param name="Id">The resolved variant identifier.</param>
/// <param name="Swaps">The resolved card pairs.</param>
/// <param name="Answer">The verdict and its explanation.</param>
/// <param name="Screened">The headline difference from screening.</param>
/// <param name="Measurement">The confirmation measurements, if confirmed.</param>
/// <param name="Interaction">The interaction summary after applying the swap.</param>
public sealed record SwapTestVariantReport(string Id, IReadOnlyList<CardSwap> Swaps, SwapAnswer Answer,
    SwapDifference Screened, SwapMeasurement? Measurement, InteractionSummary Interaction)
{
    /// <summary>Combo odds for swaps involving an unsupported combo, when measured.</summary>
    public SwapComboOdds? ComboOdds { get; init; }
}
