namespace DeckFlow.Core.Goldfish;

/// <summary>Game outcomes and interaction statistics for one simulation scenario.</summary>
public sealed class PodResult
{
    /// <summary>Collects the observed outcomes for a simulated pod.</summary>
    internal PodResult(int? bracket, GoldfishStatistics statistics, double? podClock, double? soloWinRateByPodClock = null, int rivalDelay = 0, bool randomPod = true)
    {
        Bracket = bracket;
        Games = statistics.Games;
        WinRate = (double)statistics.Wins / Games;
        WinRateInterval = GoldfishStatistics.Wilson(statistics.Wins, Games);
        WinTurns = statistics.Quartiles();
        CumulativeWins = Array.AsReadOnly(statistics.CumulativeWins());
        Wins = (statistics.Combo, statistics.Combat, statistics.CommanderDamage, statistics.Drain);
        Losses = (statistics.RivalWins, statistics.LifeLosses);
        NoResultRate = (double)(Games - statistics.Wins - statistics.RivalWins - statistics.LifeLosses) / Games;
        SpellsCountered = (double)statistics.Counters / Games;
        CommanderRemovals = (double)statistics.CommanderRemovals / Games;
        SweepersTaken = (double)statistics.Sweepers / Games;
        WinAttemptsStopped = (double)statistics.Stopped / Games;
        RivalWinsStopped = (double)statistics.RivalWinsStopped / Games;
        PodClock = podClock;
        SoloWinRateByPodClock = soloWinRateByPodClock;
        RivalDelay = rivalDelay;
        Archetypes = bracket is { } value ? statistics.ArchetypeResults(value, randomPod) : [];
    }

    /// <summary>Results for opponent archetypes represented in this pod.</summary>
    public IReadOnlyList<PodArchetypeResult> Archetypes { get; }

    /// <summary>Commander bracket, or null for solo play.</summary>
    public int? Bracket { get; }

    /// <summary>Number of games played.</summary>
    public int Games { get; }

    /// <summary>Fraction of games won.</summary>
    public double WinRate { get; }

    /// <summary>Wilson 95% confidence interval for the win rate.</summary>
    public (double Lower, double Upper) WinRateInterval { get; }

    /// <summary>Quartiles of winning turns, or null when no games were won.</summary>
    public (double First, double Median, double Third)? WinTurns { get; }

    /// <summary>Fraction of all games won by each turn, starting at turn 1.</summary>
    public IReadOnlyList<double> CumulativeWins { get; }

    /// <summary>Counts of wins by method.</summary>
    public (int Combo, int Combat, int CommanderDamage, int Drain) Wins { get; }

    /// <summary>Counts of losses by cause.</summary>
    public (int RivalWin, int LifeTotal) Losses { get; }

    /// <summary>Fraction of games ending without a winner.</summary>
    public double NoResultRate { get; }

    /// <summary>Average number of player spells countered per game.</summary>
    public double SpellsCountered { get; }

    /// <summary>Average number of commanders removed per game.</summary>
    public double CommanderRemovals { get; }

    /// <summary>Average number of rival sweepers resolved against the player per game.</summary>
    public double SweepersTaken { get; }

    /// <summary>Average number of player combo attempts stopped per game.</summary>
    public double WinAttemptsStopped { get; }

    /// <summary>Average number of rival win attempts stopped by the player per game.</summary>
    public double RivalWinsStopped { get; }

    /// <summary>Median first rival win turn against a passive player, or null for solo play.</summary>
    public double? PodClock { get; }

    /// <summary>Share of games won in solo play on or before the pod clock.</summary>
    public double? SoloWinRateByPodClock { get; }

    /// <summary>Turns added to each rival's first win attempt.</summary>
    public int RivalDelay { get; }
}
