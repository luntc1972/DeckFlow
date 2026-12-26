namespace DeckFlow.Core.Goldfish.Swaps;

/// <summary>Confirmation measurements for one variant against the current deck.</summary>
/// <param name="Headline">Difference in the fraction of solo games won by the headline turn.</param>
/// <param name="CappedWinTurn">Difference in average solo win turn, with no win counted as one turn after the limit.</param>
/// <param name="Opponents">Difference in pod win rate at each confirmed rival delay.</param>
/// <param name="Before">Health from the current deck's unbatched run.</param>
/// <param name="After">Health from the variant's unbatched run.</param>
/// <param name="SoloBefore">Pooled solo counts for the current deck.</param>
/// <param name="SoloAfter">Pooled solo counts for the variant.</param>
public sealed record SwapMeasurement(SwapDifference Headline, SwapDifference CappedWinTurn,
    IReadOnlyList<(int Delay, SwapDifference WinRate)> Opponents, GoldfishHealth? Before, GoldfishHealth? After,
    SwapTotals SoloBefore, SwapTotals SoloAfter)
{
    /// <summary>Display label for the capped average win turn.</summary>
    public static string CappedWinTurnLabel => $"Average win turn (no win counts as turn {PodRules.TurnLimit + 1})";
}
