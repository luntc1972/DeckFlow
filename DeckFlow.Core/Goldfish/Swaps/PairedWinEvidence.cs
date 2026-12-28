namespace DeckFlow.Core.Goldfish.Swaps;

/// <summary>Matched before and after game outcomes and confidence interval for their win-rate difference.</summary>
/// <param name="Counts">The four outcome counts across the matched games.</param>
/// <param name="Interval">Bounds for the difference in win rate, expressed as fractions of games.</param>
public sealed record PairedWinEvidence(PairedWinCounts Counts, PairedWinInterval Interval)
{
    internal static PairedWinEvidence FromOutcomes(ReadOnlySpan<bool> before, ReadOnlySpan<bool> after,
        int comparisons, bool provablyIdentical)
    {
        if (before.Length != after.Length)
        {
            throw new ArgumentException("Paired outcome buffers must contain the same number of games.", nameof(after));
        }

        int both = 0;
        int beforeOnly = 0;
        int afterOnly = 0;
        for (int i = 0; i < before.Length; i++)
        {
            if (before[i])
            {
                if (after[i])
                {
                    both++;
                }
                else
                {
                    beforeOnly++;
                }
            }
            else if (after[i])
            {
                afterOnly++;
            }
        }

        var counts = new PairedWinCounts(both, beforeOnly, afterOnly, before.Length - both - beforeOnly - afterOnly);
        var interval = provablyIdentical && counts.Discordant == 0
            ? new PairedWinInterval(0, 0)
            : PairedWinInterval.FromCounts(counts, comparisons);
        return new PairedWinEvidence(counts, interval);
    }
}
