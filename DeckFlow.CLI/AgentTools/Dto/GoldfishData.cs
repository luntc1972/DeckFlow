using DeckFlow.Core.Goldfish;

namespace DeckFlow.CLI.AgentTools.Dto;

/// <summary>Structured goldfish results for CLI consumers.</summary>
internal sealed class GoldfishData(GoldfishReport report, IReadOnlyList<GoldfishSkippedCombo> skippedCombos)
{
    /// <summary>The deck's results against passive opponents.</summary>
    public PodData Solo { get; } = new(report.Solo);

    /// <summary>The results for each requested bracket.</summary>
    public IReadOnlyList<PodData> Pods { get; } = report.Pods.Select(pod => new PodData(pod)).ToArray();

    /// <summary>The names of cards the simulator could not read.</summary>
    public IReadOnlyList<string> UnmodelledCardNames { get; } = report.UnmodelledCardNames;

    /// <summary>Oracle reading coverage for the simulated deck.</summary>
    public GoldfishCoverage Coverage { get; } = report.Coverage;

    /// <summary>The simulation assumptions and limits.</summary>
    public string Assumptions { get; } = report.Assumptions;

    /// <summary>The Spellbook combos excluded from the simulation and their reasons.</summary>
    public IReadOnlyList<GoldfishSkippedCombo> SkippedCombos { get; } = skippedCombos;

    /// <summary>A bracket or solo result with named JSON properties for each statistic.</summary>
    public sealed class PodData(PodResult pod)
    {
        /// <inheritdoc cref="PodResult.Bracket"/>
        public int? Bracket { get; } = pod.Bracket;

        /// <inheritdoc cref="PodResult.Games"/>
        public int Games { get; } = pod.Games;

        /// <inheritdoc cref="PodResult.WinRate"/>
        public double WinRate { get; } = pod.WinRate;

        /// <inheritdoc cref="PodResult.WinRateInterval"/>
        public Interval WinRateInterval { get; } = new(pod.WinRateInterval.Lower, pod.WinRateInterval.Upper);

        /// <inheritdoc cref="PodResult.WinTurns"/>
        public Quartiles? WinTurns { get; } = pod.WinTurns is { } turns
            ? new Quartiles(turns.First, turns.Median, turns.Third)
            : null;

        /// <inheritdoc cref="PodResult.CumulativeWins"/>
        public IReadOnlyList<double> CumulativeWins { get; } = pod.CumulativeWins;

        /// <inheritdoc cref="PodResult.Wins"/>
        public WinCounts Wins { get; } = new(pod.Wins.Combo, pod.Wins.Combat, pod.Wins.CommanderDamage, pod.Wins.Drain);

        /// <inheritdoc cref="PodResult.Losses"/>
        public LossCounts Losses { get; } = new(pod.Losses.RivalWin, pod.Losses.LifeTotal);

        /// <inheritdoc cref="PodResult.NoResultRate"/>
        public double NoResultRate { get; } = pod.NoResultRate;

        /// <inheritdoc cref="PodResult.SpellsCountered"/>
        public double SpellsCountered { get; } = pod.SpellsCountered;

        /// <inheritdoc cref="PodResult.CommanderRemovals"/>
        public double CommanderRemovals { get; } = pod.CommanderRemovals;

        /// <inheritdoc cref="PodResult.SweepersTaken"/>
        public double SweepersTaken { get; } = pod.SweepersTaken;

        /// <inheritdoc cref="PodResult.WinAttemptsStopped"/>
        public double WinAttemptsStopped { get; } = pod.WinAttemptsStopped;

        /// <inheritdoc cref="PodResult.RivalWinsStopped"/>
        public double RivalWinsStopped { get; } = pod.RivalWinsStopped;

        /// <inheritdoc cref="PodResult.PodClock"/>
        public double? PodClock { get; } = pod.PodClock;
    }

    /// <summary>Bounds of the 95% win rate interval.</summary>
    /// <param name="Lower">Lower bound.</param>
    /// <param name="Upper">Upper bound.</param>
    public sealed record Interval(double Lower, double Upper);

    /// <summary>Win turn quartiles.</summary>
    /// <param name="First">25th percentile.</param>
    /// <param name="Median">50th percentile.</param>
    /// <param name="Third">75th percentile.</param>
    public sealed record Quartiles(double First, double Median, double Third);

    /// <summary>Wins by method.</summary>
    /// <param name="Combo">Combo wins.</param>
    /// <param name="Combat">Combat wins.</param>
    /// <param name="CommanderDamage">Commander damage wins.</param>
    /// <param name="Drain">Direct damage and life loss wins.</param>
    public sealed record WinCounts(int Combo, int Combat, int CommanderDamage, int Drain);

    /// <summary>Losses by cause.</summary>
    /// <param name="RivalWin">Losses to an opposing win attempt.</param>
    /// <param name="LifeTotal">Losses from reaching zero life.</param>
    public sealed record LossCounts(int RivalWin, int LifeTotal);
}
