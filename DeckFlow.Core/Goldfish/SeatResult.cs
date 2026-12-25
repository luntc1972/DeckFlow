namespace DeckFlow.Core.Goldfish;

/// <summary>Results for the deck at this position in the table report.</summary>
/// <param name="Wins">Number of games won.</param>
/// <param name="WinRate">Share of all games won.</param>
/// <param name="WinRateLower95">Lower bound of the Wilson 95% interval.</param>
/// <param name="WinRateUpper95">Upper bound of the Wilson 95% interval.</param>
/// <param name="FirstQuartileWinTurn">First quartile of rounds among wins, if any.</param>
/// <param name="MedianWinTurn">Median round among wins, if any.</param>
/// <param name="ThirdQuartileWinTurn">Third quartile of rounds among wins, if any.</param>
/// <param name="DrainWins">Wins clinched by this deck's drain.</param>
/// <param name="Losses">Eliminations by cause and source, including in games with no winner.</param>
/// <param name="UnmodelledCards">Names of cards without a modelled effect.</param>
public sealed record SeatResult(
    int Wins,
    double WinRate,
    double WinRateLower95,
    double WinRateUpper95,
    double? FirstQuartileWinTurn,
    double? MedianWinTurn,
    double? ThirdQuartileWinTurn,
    int DrainWins,
    IReadOnlyList<TableLoss> Losses,
    IReadOnlyList<string> UnmodelledCards)
{
    /// <summary>Wins clinched by this deck's combat damage or poison.</summary>
    public int CombatWins { get; init; }

    /// <summary>Wins clinched by this deck's commander combat damage.</summary>
    public int CommanderDamageWins { get; init; }

    /// <summary>Average sweepers cast per game.</summary>
    public double SweepersCast { get; init; }

    /// <summary>Average sweepers that removed this deck's creatures per game.</summary>
    public double SweepersSuffered { get; init; }

    /// <summary>Average commander removals suffered per game.</summary>
    public double CommanderRemovals { get; init; }
}
