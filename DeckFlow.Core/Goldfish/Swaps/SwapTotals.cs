namespace DeckFlow.Core.Goldfish.Swaps;

/// <summary>Pooled counts across solo batches.</summary>
/// <param name="Games">Number of games played.</param>
/// <param name="CumulativeWins">Number of games won by each turn, starting at turn 1.</param>
/// <param name="Wins">Number of games won by each method.</param>
public sealed record SwapTotals(int Games, IReadOnlyList<double> CumulativeWins,
    (int Combo, int Combat, int CommanderDamage, int Drain) Wins);
