namespace DeckFlow.Core.Goldfish.Swaps;

/// <summary>Matched before and after game outcomes and confidence interval for their win-rate difference.</summary>
/// <param name="Counts">The four outcome counts across the matched games.</param>
/// <param name="Interval">Bounds for the difference in win rate, expressed as fractions of games.</param>
public sealed record PairedWinEvidence(PairedWinCounts Counts, PairedWinInterval Interval)
{
    /// <summary>Outcome counts among pairs where either side accessed a verified changed slot by the headline turn, when available.</summary>
    /// <remarks>Includes opening hands, draws, selected search targets, and cards revealed or taken from the library.
    /// These diagnostic counts do not condition the confidence interval.</remarks>
    public PairedWinCounts? AccessedOutcomes { get; init; }

    /// <summary>Pairs where either side accessed a verified changed slot by the headline turn, when available.</summary>
    public int? AccessedEither => AccessedOutcomes?.Games;

    /// <summary>Counts matched games by which version of the deck won.</summary>
    internal static PairedWinEvidence FromOutcomes(ReadOnlySpan<bool> before, ReadOnlySpan<bool> after,
        int comparisons, bool provablyIdentical, SwapAccessCatalog.Pair? access = null)
    {
        if (before.Length != after.Length)
        {
            throw new ArgumentException("Paired outcome buffers must contain the same number of games.", nameof(after));
        }

        var accessPair = access.GetValueOrDefault();
        var beforeAccess = accessPair.Before.Span;
        var afterAccess = accessPair.After.Span;
        int mask = accessPair.Mask;
        var outcomes = new OutcomeCounts();
        var accessed = new OutcomeCounts();
        for (int i = 0; i < before.Length; i++)
        {
            outcomes.Add(before[i], after[i]);
            if (mask != 0 && ((beforeAccess[i] | afterAccess[i]) & mask) != 0)
            {
                accessed.Add(before[i], after[i]);
            }
        }

        var counts = outcomes.ToCounts();
        var interval = provablyIdentical && counts.Discordant == 0
            ? new PairedWinInterval(0, 0)
            : PairedWinInterval.FromCounts(counts, comparisons);
        return new PairedWinEvidence(counts, interval)
        {
            AccessedOutcomes = access.HasValue ? accessed.ToCounts() : null,
        };
    }

    /// <summary>Accumulates joint and discordant results for two deck variants.</summary>
    private struct OutcomeCounts
    {
        private int _both;
        private int _beforeOnly;
        private int _afterOnly;
        private int _games;

        /// <summary>Tallies one pair of game outcomes.</summary>
        internal void Add(bool before, bool after)
        {
            _games++;
            if (before && after)
            {
                _both++;
            }
            else if (before)
            {
                _beforeOnly++;
            }
            else if (after)
            {
                _afterOnly++;
            }
        }

        /// <summary>Returns the accumulated counts for interval estimation.</summary>
        internal readonly PairedWinCounts ToCounts() =>
            new(_both, _beforeOnly, _afterOnly, _games - _both - _beforeOnly - _afterOnly);
    }
}
