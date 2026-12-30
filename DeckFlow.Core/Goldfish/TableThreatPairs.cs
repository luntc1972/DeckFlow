namespace DeckFlow.Core.Goldfish;

/// <summary>Stores the paired present and absent outcomes used to confirm card effects.</summary>
internal sealed class TableThreatPairs
{
    internal const int RowSize = 1 + PodRules.HandSize + TableGame.EarlyDrawCount;
    private readonly List<byte[]> _chunks = [];

    internal int Count { get; private set; }

    /// <summary>Appends a batch of paired scenario outcomes.</summary>
    internal void Add(byte[] rows)
    {
        if (rows.Length > 0)
        {
            _chunks.Add(rows);
            Count += rows.Length / RowSize;
        }
    }

    // Why: Keeping both winners in one byte lets the shuffle move them together.
    /// <summary>Packs the present and absent winners into one compact row.</summary>
    internal static byte Encode(int? present, int? absent) =>
        (byte)(((present.GetValueOrDefault(-1) + 1) << 3) | (absent.GetValueOrDefault(-1) + 1));

    /// <summary>Counts a seat's winners and exposure across the paired samples.</summary>
    internal void CountOutcomes(int seat, Sample[] early, ref Sample total, CancellationToken token, int? shuffleSeed)
    {
        byte[]? shuffled = shuffleSeed is int seed ? ShuffledWinners(seed, token) : null;
        int index = 0;
        foreach (var chunk in _chunks)
        {
            token.ThrowIfCancellationRequested();
            ReadOnlySpan<byte> rows = chunk.AsSpan();
            for (int offset = 0; offset < rows.Length; offset += RowSize)
            {
                byte winners = shuffled is null ? rows[offset] : shuffled[index++];
                bool presentWin = (winners >> 3) == seat + 1;
                bool absentWin = (winners & 7) == seat + 1;
                total.Add(presentWin, absentWin);
                foreach (byte card in rows.Slice(offset + 1, RowSize - 1))
                {
                    if (card != 0)
                    {
                        early[card].Add(presentWin, absentWin);
                    }
                }
            }
        }
    }

    /// <summary>Permutes the recorded winner outcomes for a control comparison.</summary>
    private byte[] ShuffledWinners(int seed, CancellationToken token)
    {
        var winners = new byte[Count];
        int index = 0;
        foreach (var chunk in _chunks)
        {
            token.ThrowIfCancellationRequested();
            ReadOnlySpan<byte> rows = chunk.AsSpan();
            for (int offset = 0; offset < rows.Length; offset += RowSize)
            {
                winners[index++] = rows[offset];
            }
        }

        new Random(seed).Shuffle(winners);
        return winners;
    }

    /// <summary>Stores the counts for a subset of paired scenarios.</summary>
    internal struct Sample
    {
        internal int Count { get; private set; }
        private int PresentWins { get; set; }
        private int AbsentWins { get; set; }
        private int ChangedWinners { get; set; }

        internal double PresentWinRate => (double)PresentWins / Count;
        internal double AbsentWinRate => (double)AbsentWins / Count;
        internal double Change => (double)(PresentWins - AbsentWins) / Count;
        internal double VarianceOfMean => (ChangedWinners / (double)Count - Change * Change) / (Count - 1);
        internal double StandardError => Math.Sqrt(VarianceOfMean);

        /// <summary>Accumulates this seat's wins for another present and absent game pair.</summary>
        internal void Add(bool presentWon, bool absentWon)
        {
            Count++;
            PresentWins += presentWon ? 1 : 0;
            AbsentWins += absentWon ? 1 : 0;
            ChangedWinners += presentWon != absentWon ? 1 : 0;
        }

        /// <summary>Subtracts the counts of a subset from a paired outcome sample.</summary>
        internal readonly Sample Minus(Sample early) => new()
        {
            Count = Count - early.Count,
            PresentWins = PresentWins - early.PresentWins,
            AbsentWins = AbsentWins - early.AbsentWins,
            ChangedWinners = ChangedWinners - early.ChangedWinners,
        };
    }
}
