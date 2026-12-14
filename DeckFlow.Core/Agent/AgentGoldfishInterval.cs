namespace DeckFlow.Core.Agent;

/// <summary>A descriptive 95% interval or the reason its bounds are unavailable.</summary>
/// <param name="Method">The method identifier.</param>
/// <param name="Lower">The lower bound, if available.</param>
/// <param name="Upper">The upper bound, if available.</param>
/// <param name="Note">The explanation for unavailable bounds, if any.</param>
public sealed record AgentGoldfishInterval(string Method, double? Lower, double? Upper, string? Note)
{
    private const double Z = 1.96;
    private const string WilsonMethod = "wilson-score-95";
    private const string NormalMethod = "normal-approximation-95";
    private const string NoVariation = "no interval (no observed variation)";

    /// <summary>Computes a 95% Wilson score interval for a proportion.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The sample is empty or the success count is outside the sample.</exception>
    public static AgentGoldfishInterval WilsonScore95(int successCount, int sampleCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleCount);
        ArgumentOutOfRangeException.ThrowIfNegative(successCount);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(successCount, sampleCount);

        double proportion = (double)successCount / sampleCount;
        double zSquaredOverN = Z * Z / sampleCount;
        double denominator = 1 + zSquaredOverN;
        double center = (proportion + zSquaredOverN / 2) / denominator;
        double margin = Z * Math.Sqrt((proportion * (1 - proportion) + zSquaredOverN / 4) / sampleCount) / denominator;
        double lower = successCount == 0 ? 0 : center - margin;
        double upper = successCount == sampleCount ? 1 : center + margin;
        return new AgentGoldfishInterval(WilsonMethod, lower, upper, null);
    }

    /// <summary>Computes a 95% normal approximation interval using the sample standard deviation.</summary>
    public static AgentGoldfishInterval NormalApproximation95(IReadOnlyList<double> samples)
    {
        double mean = 0;
        double squaredDeviations = 0;
        for (int i = 0; i < samples.Count; i++)
        {
            double sample = samples[i];
            double deviation = sample - mean;
            mean += deviation / (i + 1);
            squaredDeviations += deviation * (sample - mean);
        }

        double sampleVariance = samples.Count > 1 ? squaredDeviations / (samples.Count - 1) : 0;
        if (sampleVariance > 0)
        {
            double margin = Z * Math.Sqrt(sampleVariance) / Math.Sqrt(samples.Count);
            return new AgentGoldfishInterval(NormalMethod, mean - margin, mean + margin, null);
        }

        return new AgentGoldfishInterval(NormalMethod, null, null, NoVariation);
    }
}
