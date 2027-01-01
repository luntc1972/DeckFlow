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
    /// <summary>One-based position in the prepared table.</summary>
    public int Position { get; init; }

    /// <summary>Name of the commander or commanders.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Share of nonland card copies whose text was fully read.</summary>
    public double ReadShare { get; init; }

    /// <summary>Reading coverage when the seat has approximate cards.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public GoldfishCoverage? ApproximateCoverage { get; init; }

    /// <summary>Win-plan contributions and interaction coverage evaluated for this deck.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public TableDeckExplanation? Explanation { get; init; }

    /// <summary>Wins clinched by this deck's combat damage or poison.</summary>
    public int CombatWins { get; init; }

    /// <summary>Wins closed by spending counters for lethal damage. The historical property name preserves report compatibility.</summary>
    public int WalkingBallistaWins { get; init; }

    /// <summary>Wins clinched by this deck's commander combat damage.</summary>
    public int CommanderDamageWins { get; init; }

    /// <summary>Wins as the last deck standing, after the final opponent ran out of cards or paid its own last life.</summary>
    public int OutlastedWins { get; init; }

    /// <summary>Average sweepers cast per game.</summary>
    public double SweepersCast { get; init; }

    /// <summary>Average sweepers that removed this deck's creatures per game.</summary>
    public double SweepersSuffered { get; init; }

    /// <summary>Average commander removals suffered per game.</summary>
    public double CommanderRemovals { get; init; }

    /// <summary>Average instant removal attempts against this deck's commander before declaring attackers.</summary>
    public double PrecombatCommanderRemovalAttempts { get; init; }

    /// <summary>Average counterspells used to protect this deck's commander or a modeled combo piece.</summary>
    public double CoreRemovalCounterspellsUsed { get; init; }

    /// <summary>Average permanent protection spells used to defend this deck's commander or a modeled combo piece.</summary>
    public double CoreRemovalHeroicInterventionsUsed { get; init; }

    /// <summary>Average spells countered by opponents per game.</summary>
    public double SpellsCountered { get; init; }

    /// <summary>Average counterspells used per game.</summary>
    public double CounterspellsUsed { get; init; }

    /// <summary>Average games won by combo per game played.</summary>
    public double ComboWins { get; init; }

    /// <summary>Average losses to combo per game.</summary>
    public double ComboLosses { get; init; }

    /// <summary>Average combo attempts stopped by opponents per game.</summary>
    public double CombosStopped { get; init; }
    /// <summary>Win rates for the low and high scenarios, when run.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public GoldfishScenarios? Scenarios { get; init; }
}
