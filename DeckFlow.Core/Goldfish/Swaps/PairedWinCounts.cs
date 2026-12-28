namespace DeckFlow.Core.Goldfish.Swaps;

/// <summary>Outcomes at the headline turn for games paired by seed and game number.</summary>
/// <param name="BothWin">Pairs in which both decks won by the headline turn.</param>
/// <param name="BeforeOnly">Pairs in which only the original deck won by the headline turn.</param>
/// <param name="AfterOnly">Pairs in which only the swapped deck won by the headline turn.</param>
/// <param name="NeitherWin">Pairs in which neither deck won by the headline turn.</param>
public readonly record struct PairedWinCounts(int BothWin, int BeforeOnly, int AfterOnly, int NeitherWin)
{
    /// <summary>The number of matched game pairs.</summary>
    public int Games => checked(BothWin + BeforeOnly + AfterOnly + NeitherWin);

    /// <summary>The number of pairs in which only one deck won.</summary>
    public int Discordant => checked(BeforeOnly + AfterOnly);

    /// <summary>The observed change in win probability, or <see cref="double.NaN"/> when there are no pairs.</summary>
    public double Difference => (AfterOnly - (double)BeforeOnly) / Games;
}
