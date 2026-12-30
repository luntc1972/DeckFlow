namespace DeckFlow.Core.Goldfish.Swaps;

/// <summary>A confidence interval for the change in paired win probability.</summary>
/// <param name="Lower">The lower bound as a probability difference.</param>
/// <param name="Upper">The upper bound as a probability difference.</param>
public readonly record struct PairedWinInterval(double Lower, double Upper)
{
    private const int BisectionSteps = 64;
    private const double FamilyErrorRate = 0.05;

    /// <summary>Computes a paired win-rate interval from matched outcome counts.</summary>
    internal static PairedWinInterval FromCounts(PairedWinCounts counts, int comparisons = 1)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(comparisons);
        long gameCount = (long)counts.BothWin + counts.BeforeOnly + counts.AfterOnly + counts.NeitherWin;
        if (counts.BothWin < 0 || counts.BeforeOnly < 0 || counts.AfterOnly < 0 || counts.NeitherWin < 0
            || gameCount is < 1 or > int.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(counts), counts, "Paired outcome counts must be nonnegative with a positive game total.");
        }

        // Split the family error across the discordance and conditional after-only bounds, with two tails each.
        double tail = FamilyErrorRate / (4d * comparisons);
        var (lowerDiscordance, upperDiscordance) = BinomialBounds(counts.Discordant, (int)gameCount, tail);
        var (lowerAfter, upperAfter) = BinomialBounds(counts.AfterOnly, counts.Discordant, tail);

        // The difference is discordance times (2 * conditional after-only probability - 1).
        double lowerDirection = 2 * lowerAfter - 1;
        double upperDirection = 2 * upperAfter - 1;
        return new(
            Math.Min(lowerDiscordance * lowerDirection, upperDiscordance * lowerDirection),
            Math.Max(lowerDiscordance * upperDirection, upperDiscordance * upperDirection));
    }

    /// <summary>Finds the binomial confidence bounds for the given sample.</summary>
    private static (double Lower, double Upper) BinomialBounds(int successes, int trials, double tail)
    {
        double lower = 1 - UpperLimit(trials - successes, trials, tail);
        return (lower, UpperLimit(successes, trials, tail));
    }

    /// <summary>Solves for the upper probability limit at the requested tail level.</summary>
    private static double UpperLimit(int successes, int trials, double tail)
    {
        if (successes == trials)
        {
            return 1;
        }

        if (successes == 0)
        {
            return -double.ExpM1(Math.Log(tail) / trials);
        }

        // Invert the binomial lower tail above the observed proportion so each recurrence term decreases.
        double lower = (double)successes / trials;
        double upper = 1;
        double logCoefficient = LogBinomialCoefficient(trials, successes);
        for (int step = 0; step < BisectionSteps; step++)
        {
            double midpoint = lower + (upper - lower) / 2;
            if (midpoint == lower || midpoint == upper)
            {
                break;
            }

            if (LowerTail(successes, trials, midpoint, logCoefficient) > tail)
            {
                lower = midpoint;
            }
            else
            {
                upper = midpoint;
            }
        }

        return upper;
    }

    /// <summary>Evaluates the cumulative probability of at most the observed count.</summary>
    private static double LowerTail(int successes, int trials, double probability, double logCoefficient)
    {
        double failureProbability = 1 - probability;
        double ratio = failureProbability / probability;
        double term = Math.Exp(logCoefficient + successes * Math.Log(probability)
            + (trials - successes) * double.LogP1(-probability));
        double sum = term;
        for (int k = successes; k > 0; k--)
        {
            term *= ratio * k / (trials - k + 1);
            double next = sum + term;
            if (next == sum)
            {
                break;
            }

            sum = next;
        }

        return sum;
    }

    /// <summary>Computes the logarithm of the number of ways to choose the observed successes.</summary>
    private static double LogBinomialCoefficient(int trials, int successes)
    {
        int smallerCount = Math.Min(successes, trials - successes);
        double logCoefficient = 0;
        for (int i = 1; i <= smallerCount; i++)
        {
            logCoefficient += double.LogP1((trials - smallerCount) / (double)i);
        }

        return logCoefficient;
    }
}
