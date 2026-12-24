namespace DeckFlow.Core.Goldfish;

internal sealed class GoldfishStatistics
{
    internal enum Outcome { None, Combo, Combat, CommanderDamage, Drain, RivalWin, LifeTotal }

    private readonly int[] _winsByTurn = new int[PodRules.TurnLimit + 1];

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

    internal (double First, double Median, double Third)? Quartiles() =>
        Wins == 0 ? null : (Quantile(_winsByTurn, Wins, .25), Quantile(_winsByTurn, Wins, .5),
            Quantile(_winsByTurn, Wins, .75));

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
