namespace DeckFlow.Core.Goldfish;

/// <summary>Accumulates game outcomes and derives summary statistics.</summary>
internal sealed class GoldfishStatistics(Memory<bool> recordedWins = default, int? recordedWinByTurn = null,
    GoldfishAccessCapture access = default)
{
    internal const double Normal95Multiplier = 1.96;

    internal enum Outcome { None, Combo, Combat, CommanderDamage, Drain, RivalWin, LifeTotal }

    private readonly int[] _winsByTurn = new int[PodRules.TurnLimit + 1];

    private static readonly int ArchetypeCount = Enum.GetValues<PodArchetype>().Length;

    private readonly int[,] _gamesBySeats = new int[ArchetypeCount, PodRules.Rivals + 1];
    private readonly int[,] _winsBySeats = new int[ArchetypeCount, PodRules.Rivals + 1];
    private readonly int[] _winAttemptLosses = new int[ArchetypeCount];
    private readonly int[] _damageLosses = new int[ArchetypeCount];

    internal int Games { get; private set; }
    internal int Wins => Combo + Combat + CommanderDamage + Drain;
    internal int Combo { get; private set; }
    internal int Combat { get; private set; }
    internal int CommanderDamage { get; private set; }
    internal int Drain { get; private set; }
    internal int RivalWins { get; private set; }
    internal int LifeLosses { get; private set; }
    internal int Counters { get; set; }
    internal int CommanderRemovals { get; set; }
    internal int Sweepers { get; set; }
    internal int Stopped { get; set; }
    internal int RivalWinsStopped { get; set; }

    /// <summary>Determines whether an outcome counts as a win in this setting.</summary>
    internal static bool IsWin(Outcome outcome) =>
        outcome is Outcome.Combo or Outcome.Combat or Outcome.CommanderDamage or Outcome.Drain;

    /// <summary>Incorporates another set of simulation observations.</summary>
    internal void Add(Outcome result, int turn)
    {
        Games++;
        switch (result)
        {
            case Outcome.Combo: Combo++; break;
            case Outcome.Combat: Combat++; break;
            case Outcome.CommanderDamage: CommanderDamage++; break;
            case Outcome.Drain: Drain++; break;
            case Outcome.RivalWin: RivalWins++; return;
            case Outcome.LifeTotal: LifeLosses++; return;
            default: return;
        }

        _winsByTurn[turn]++;
    }

    internal bool TracksSlotAccess => !access.Slots.IsEmpty;

    /// <summary>Records the game’s access to the monitored deck slots.</summary>
    internal void RecordSlotAccess(int id, int turn)
    {
        if (turn <= recordedWinByTurn)
        {
            access.Record(Games, id);
        }
    }

    /// <summary>Adds one game to the outcome and finish-turn distributions.</summary>
    internal void AddGame(Outcome result, int turn, GoldfishRival[] rivals, PodArchetype? losingOpponent)
    {
        int won = IsWin(result) ? 1 : 0;
        if (!recordedWins.IsEmpty)
        {
            // Solo curves start at turn one, whereas the overall pod win rate counts every win.
            recordedWins.Span[Games] = won != 0 && (recordedWinByTurn is not int limit || turn > 0 && turn <= limit);
        }

        Add(result, turn);

        Span<int> seats = stackalloc int[ArchetypeCount];
        seats.Clear();
        foreach (GoldfishRival rival in rivals)
        {
            if (rival.Profile?.Archetype is { } archetype)
            {
                seats[(int)archetype]++;
            }
        }

        for (int i = 0; i < seats.Length; i++)
        {
            _gamesBySeats[i, seats[i]]++;
            _winsBySeats[i, seats[i]] += won;
        }

        if (losingOpponent is { } opponent)
        {
            if (result == Outcome.RivalWin)
            {
                _winAttemptLosses[(int)opponent]++;
            }
            else if (result == Outcome.LifeTotal)
            {
                _damageLosses[(int)opponent]++;
            }
        }
    }

    /// <summary>Summarizes performance against each modeled opponent archetype.</summary>
    internal IReadOnlyList<PodArchetypeResult> ArchetypeResults(int bracket, bool randomPod)
    {
        var results = new List<PodArchetypeResult>();
        foreach (var (profile, odds) in PodProfile.ArchetypesForBracket(bracket))
        {
            PodArchetype archetype = profile.Archetype!.Value;
            int index = (int)archetype;
            int seats = 0;
            int games = 0;
            int wins = 0;
            for (int count = 1; count <= PodRules.Rivals; count++)
            {
                seats += count * _gamesBySeats[index, count];
                games += _gamesBySeats[index, count];
                wins += _winsBySeats[index, count];
            }

            if (games > 0)
            {
                results.Add(new(archetype, (double)seats / (Games * PodRules.Rivals), games, (double)wins / games,
                    Wilson(wins, games), _winAttemptLosses[index], _damageLosses[index],
                    randomPod ? ReweightedWinRate(index, odds, 2 * odds) : null,
                    randomPod ? ReweightedWinRate(index, odds, odds / 2) : null));
            }
        }

        return results.AsReadOnly();
    }

    /// <summary>Estimates the win rate at the requested mix of opponent profiles.</summary>
    private double ReweightedWinRate(int archetype, double odds, double targetOdds)
    {
        double present = targetOdds / odds;
        double absent = (1 - targetOdds) / (1 - odds);
        double games = 0;
        double wins = 0;
        for (int seats = 0; seats <= PodRules.Rivals; seats++)
        {
            double weight = Math.Pow(present, seats) * Math.Pow(absent, PodRules.Rivals - seats);
            games += weight * _gamesBySeats[archetype, seats];
            wins += weight * _winsBySeats[archetype, seats];
        }

        return wins / games;
    }

    /// <summary>Computes the proportion of trials won by each turn.</summary>
    internal double[] CumulativeWins()
    {
        var result = new double[PodRules.TurnLimit];
        int cumulative = 0;
        for (int turn = 1; turn <= result.Length; turn++)
        {
            cumulative += _winsByTurn[turn];
            result[turn - 1] = (double)cumulative / Games;
        }

        return result;
    }

    /// <summary>Finds the lower quartile, median and upper quartile of a turn distribution.</summary>
    internal (double First, double Median, double Third)? Quartiles() =>
        Wins == 0 ? null : (Quantile(_winsByTurn, Wins, .25), Quantile(_winsByTurn, Wins, .5),
            Quantile(_winsByTurn, Wins, .75));

    /// <summary>Computes the Wilson interval for an observed proportion.</summary>
    internal static (double Lower, double Upper) Wilson(int wins, int games)
    {
        const double z = 1.959963984540054;
        double rate = (double)wins / games;
        double adjustment = z * z / games;
        double center = (rate + adjustment / 2) / (1 + adjustment);
        double radius = z * Math.Sqrt((rate * (1 - rate) + adjustment / 4) / games) / (1 + adjustment);
        return (wins == 0 ? 0 : Math.Max(0, center - radius),
            wins == games ? 1 : Math.Min(1, center + radius));
    }

    /// <summary>Finds the turn at the requested cumulative rank in a frequency table.</summary>
    internal static double Quantile(int[] counts, int total, double fraction)
    {
        double rank = (total - 1) * fraction;
        int lower = (int)rank;
        int upper = (int)Math.Ceiling(rank);
        int before = 0;
        int first = -1;
        for (int i = 0; i < counts.Length; i++)
        {
            before += counts[i];
            if (before > lower && first < 0)
            {
                first = i;
            }

            if (before > upper)
            {
                return first + (rank - lower) * (i - first);
            }
        }

        throw new ArgumentException("Quantile counts do not match the sample size.", nameof(total));
    }
}
