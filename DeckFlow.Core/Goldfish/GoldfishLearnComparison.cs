namespace DeckFlow.Core.Goldfish;

/// <summary>Results from playing both policies on the same fresh shuffles.</summary>
/// <param name="Games">The number of pairs played.</param>
/// <param name="BothWon">The number of pairs in which both policies won.</param>
/// <param name="WinRate">Win rates and the paired difference as fractions.</param>
/// <param name="MeanWinTurn">Mean win turns and the paired difference, when available.</param>
public sealed record GoldfishLearnComparison(int Games, int BothWon, GoldfishLearnMetric WinRate,
    GoldfishLearnMetric MeanWinTurn);
