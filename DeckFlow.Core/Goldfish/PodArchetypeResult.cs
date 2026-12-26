namespace DeckFlow.Core.Goldfish;

/// <summary>Results for one opponent archetype in a bracket.</summary>
/// <param name="Archetype">Opponent archetype.</param>
/// <param name="SeatShare">Fraction of all opponent seats held.</param>
/// <param name="GamesPresent">Games with at least one opponent of this archetype.</param>
/// <param name="WinRate">Player win rate when this archetype was present.</param>
/// <param name="WinRateInterval">95% Wilson interval for that win rate.</param>
/// <param name="WinAttemptLosses">Losses caused by this archetype's win attempts.</param>
/// <param name="DamageLosses">Losses caused by this archetype's damage.</param>
/// <param name="TwiceAsCommonWinRate">Estimated win rate at twice the seat odds, when sampled.</param>
/// <param name="HalfAsCommonWinRate">Estimated win rate at half the seat odds, when sampled.</param>
public sealed record PodArchetypeResult(
    PodArchetype Archetype,
    double SeatShare,
    int GamesPresent,
    double WinRate,
    (double Lower, double Upper) WinRateInterval,
    int WinAttemptLosses,
    int DamageLosses,
    double? TwiceAsCommonWinRate,
    double? HalfAsCommonWinRate);
