using DeckFlow.Core.Goldfish.Swaps;
using Xunit;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Verifies the uncertainty calculation for differences in matched game outcomes.</summary>
public sealed class PairedWinIntervalTests
{
    /// <summary>Checks the nonzero closed-form interval when all paired results agree.</summary>
    [Fact]
    public void FromCounts_NoDiscordance_ReturnsClosedFormUncertainty()
    {
        const int games = 10_000;
        double expectedUpper = 1 - Math.Pow(0.05 / 4, 1d / games);
        var counts = new PairedWinCounts(5_000, 0, 0, 5_000);

        var interval = PairedWinInterval.FromCounts(counts);

        Assert.Equal(games, counts.Games);
        Assert.Equal(0, counts.Discordant);
        Assert.Equal(0, counts.Difference);
        Assert.True(interval.Lower < 0);
        Assert.True(interval.Upper > 0);
        Assert.Equal(-expectedUpper, interval.Lower, 12);
        Assert.Equal(expectedUpper, interval.Upper, 12);
    }

    /// <summary>Checks that swapping the variants reverses the sign and reflects the interval.</summary>
    [Fact]
    public void FromCounts_ReversedPairs_ReflectsIntervalAndDifference()
    {
        var improvement = new PairedWinCounts(3_500, 100, 300, 6_100);
        var regression = new PairedWinCounts(3_500, 300, 100, 6_100);

        var positive = PairedWinInterval.FromCounts(improvement);
        var negative = PairedWinInterval.FromCounts(regression);

        Assert.Equal(400, improvement.Discordant);
        Assert.Equal(0.02, improvement.Difference, 12);
        Assert.Equal(-improvement.Difference, regression.Difference, 12);
        Assert.InRange(positive.Lower, 0.01, improvement.Difference);
        Assert.InRange(positive.Upper, improvement.Difference, 0.04);
        Assert.Equal(-positive.Lower, negative.Upper, 12);
        Assert.Equal(-positive.Upper, negative.Lower, 12);
    }

    /// <summary>Checks that more simultaneous comparisons widen a sparse result's interval.</summary>
    [Fact]
    public void FromCounts_LargerFamily_WidensSparseInterval()
    {
        var counts = new PairedWinCounts(4_000, 3, 8, 5_989);

        var single = PairedWinInterval.FromCounts(counts);
        var multiple = PairedWinInterval.FromCounts(counts, comparisons: 5);

        Assert.True(multiple.Lower < single.Lower);
        Assert.True(multiple.Upper > single.Upper);
    }

    /// <summary>Verifies the upper boundary when every observed improvement favors the variant.</summary>
    [Fact]
    public void FromCounts_OnlyAfterWins_ReachesUpperBoundary()
    {
        var interval = PairedWinInterval.FromCounts(new(0, 0, 100, 0));
        double lower = Math.Pow(0.05 / 4, 1d / 100);

        Assert.Equal(lower * (2 * lower - 1), interval.Lower, 12);
        Assert.Equal(1, interval.Upper);
    }

    /// <summary>Enumerates paired samples to check the interval against its allocated coverage.</summary>
    [Theory]
    [InlineData(20, 0.01, 0.65, 1)]
    [InlineData(25, 0.08, 0.82, 3)]
    [InlineData(22, 0.30, 0.20, 1)]
    [InlineData(18, 0.90, 0.98, 5)]
    public void FromCounts_EnumeratedPairedSamples_MeetsAllocatedCoverage(
        int games, double discordanceProbability, double afterProbability, int comparisons)
    {
        double trueDifference = discordanceProbability * (2 * afterProbability - 1);
        double coverage = 0;
        for (int discordant = 0; discordant <= games; discordant++)
        {
            double discordanceMass = BinomialProbability(discordant, games, discordanceProbability);
            for (int afterOnly = 0; afterOnly <= discordant; afterOnly++)
            {
                var counts = new PairedWinCounts(0, discordant - afterOnly, afterOnly, games - discordant);
                var interval = PairedWinInterval.FromCounts(counts, comparisons);
                if (interval.Lower <= trueDifference && trueDifference <= interval.Upper)
                {
                    coverage += discordanceMass * BinomialProbability(afterOnly, discordant, afterProbability);
                }
            }
        }

        Assert.InRange(coverage, 1 - 0.05 / comparisons - 1e-12, 1 + 1e-12);
    }

    /// <summary>Rejects paired counts outside the required sample bounds.</summary>
    [Theory]
    [InlineData(0, 0, 0, 0, 1)]
    [InlineData(1, -1, 0, 2, 1)]
    [InlineData(int.MaxValue, 0, 0, 1, 1)]
    [InlineData(1, 0, 0, 0, 0)]
    public void FromCounts_InvalidInput_Throws(int both, int before, int after, int neither, int comparisons)
    {
        var counts = new PairedWinCounts(both, before, after, neither);

        Assert.Throws<ArgumentOutOfRangeException>(() => PairedWinInterval.FromCounts(counts, comparisons));
    }

    /// <summary>Calculates the probability of an exact success count for the coverage enumeration.</summary>
    private static double BinomialProbability(int successes, int trials, double probability)
    {
        double coefficient = 1;
        for (int i = 1; i <= successes; i++)
        {
            coefficient *= (trials - i + 1) / (double)i;
        }

        return coefficient * Math.Pow(probability, successes) * Math.Pow(1 - probability, trials - successes);
    }
}
