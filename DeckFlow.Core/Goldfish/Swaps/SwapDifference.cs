namespace DeckFlow.Core.Goldfish.Swaps;

/// <summary>Paired difference between a variant and the current deck.</summary>
/// <param name="Mean">Average of the per-batch differences, variant minus current.</param>
/// <param name="Margin">Half-width of the 95% confidence interval.</param>
public sealed record SwapDifference(double Mean, double Margin)
{
    /// <summary>Whether the interval lies entirely above zero.</summary>
    public bool IsGain => Mean - Margin > 0;

    /// <summary>Whether the interval lies entirely below zero.</summary>
    public bool IsLoss => Mean + Margin < 0;

    /// <summary>Computes the measured differences between the original and replacement decks.</summary>
    internal static SwapDifference From(IReadOnlyList<double> differences)
    {
        double mean = differences.Average();
        double squaredDeviations = differences.Sum(value => (value - mean) * (value - mean));
        double standardDeviation = Math.Sqrt(squaredDeviations / (differences.Count - 1));
        return new SwapDifference(mean, 2.093 * standardDeviation / Math.Sqrt(differences.Count));
    }
}
