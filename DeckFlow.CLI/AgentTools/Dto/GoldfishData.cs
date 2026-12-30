using System.Text.Json.Serialization;
using DeckFlow.Core.Goldfish;

namespace DeckFlow.CLI.AgentTools.Dto;

/// <summary>Structured goldfish results for CLI consumers.</summary>
internal sealed class GoldfishData(GoldfishReport report, IReadOnlyList<GoldfishSkippedCombo> skippedCombos)
{
    public int Seed { get; init; }
    public string CardRulesHash { get; } = report.CardRulesHash;
    public IReadOnlyList<string> CardRulesDetails { get; init; } = [];
    public string? ReadingsHash { get; init; }

    /// <summary>Deck health measurements and matched creature wipe results.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GoldfishHealth? Health { get; } = report.Health;

    /// <summary>The deck's results against passive opponents.</summary>
    public PodData Solo { get; } = new(report.Solo, report.ReadingComparison?.SoloWinRateWithoutReadings);

    /// <summary>The results for each requested bracket.</summary>
    public IReadOnlyList<PodData> Pods { get; } =
        report.Pods.Select((pod, index) => new PodData(pod, report.ReadingComparison?.PodWinRatesWithoutReadings[index], report.Scenarios?[index])).ToArray();

    /// <inheritdoc cref="GoldfishReport.RivalDelay"/>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int RivalDelay { get; } = report.RivalDelay;

    /// <summary>Named opponent lineup, when requested.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<PodArchetype>? Pod { get; } = report.Pod;

    /// <inheritdoc cref="GoldfishReport.PacePods"/>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<PodData>? PacePods { get; } =
        report.PacePods.Count == 0 ? null : report.PacePods.Select(pod => new PodData(pod, null)).ToArray();

    /// <summary>Plain-language descriptions of every AI reading in force.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? AppliedReadings { get; } = report.ReadingComparison?.AppliedReadings;

    /// <summary>Names of cards with an AI reading in force.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? AiReadCards { get; } = report.ReadingComparison?.AiReadCards;

    /// <summary>Fully read nonland copies with no AI readings.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? CodeReadFullCopies { get; } = report.ReadingComparison?.CodeReadFullCopies;

    /// <summary>The names of cards the simulator could not read.</summary>
    public IReadOnlyList<string> UnmodelledCardNames { get; } = report.UnmodelledCardNames;

    /// <summary>Nonland copies with at least one approximate AI reading.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? AiApproximateCopies { get; } = report.ReadingComparison?.AiApproximateCopies;

    /// <summary>Oracle reading coverage for the simulated deck.</summary>
    public GoldfishCoverage Coverage { get; } = report.Coverage;

    /// <summary>Whether opponent-cast effects do nothing in the solo run because opponents never cast.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool OpponentCastEffectsInactiveInSolo { get; } = report.Coverage.Approximation?.RespondsToOpponentCasts == true;

    /// <summary>The simulation assumptions and limits.</summary>
    public string Assumptions { get; } = report.Assumptions;

    /// <summary>The Spellbook combos excluded from the simulation and their reasons.</summary>
    public IReadOnlyList<GoldfishSkippedCombo> SkippedCombos { get; } = skippedCombos;

    /// <inheritdoc cref="GoldfishReport.LearnedPlay"/>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<GoldfishLearnReport>? LearnedPlay { get; } = report.LearnedPlay;

    /// <summary>A bracket or solo result with named JSON properties for each statistic.</summary>
    public sealed class PodData(PodResult pod, double? winRateWithoutReadings, GoldfishScenarios? scenarios = null)
    {
        /// <inheritdoc cref="PodResult.Bracket"/>
        public int? Bracket { get; } = pod.Bracket;

        /// <inheritdoc cref="PodResult.Games"/>
        public int Games { get; } = pod.Games;

        /// <inheritdoc cref="PodResult.WinRate"/>
        public double WinRate { get; } = pod.WinRate;

        /// <summary>The matched win rate without AI readings.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public double? WinRateWithoutReadings { get; } = winRateWithoutReadings;

        /// <summary>Matched win rates for the low and high scenarios.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public GoldfishScenarios? Scenarios { get; } = scenarios;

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

        /// <inheritdoc cref="PodResult.SoloWinRateByPodClock"/>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public double? SoloWinRateByPodClock { get; } = pod.SoloWinRateByPodClock;

        /// <inheritdoc cref="PodResult.RivalDelay"/>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int RivalDelay { get; } = pod.RivalDelay;

        /// <summary>Results for the opponent archetypes present.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public IReadOnlyList<ArchetypeData>? Archetypes { get; } = pod.Archetypes.Count == 0
            ? null : Array.AsReadOnly(pod.Archetypes.Select(result => new ArchetypeData(
                result.Archetype, result.SeatShare, result.GamesPresent, result.WinRate,
                new Interval(result.WinRateInterval.Lower, result.WinRateInterval.Upper),
                result.WinAttemptLosses, result.DamageLosses, result.TwiceAsCommonWinRate, result.HalfAsCommonWinRate)).ToArray());
    }

    /// <summary>JSON result for one opponent archetype.</summary>
    /// <param name="Archetype">Opponent archetype.</param>
    /// <param name="SeatShare">Fraction of opponent seats held.</param>
    /// <param name="GamesPresent">Games with at least one such opponent.</param>
    /// <param name="WinRate">Player win rate in those games.</param>
    /// <param name="WinRateInterval">95% Wilson interval.</param>
    /// <param name="WinAttemptLosses">Losses to this archetype's win attempts.</param>
    /// <param name="DamageLosses">Losses to this archetype's damage.</param>
    /// <param name="TwiceAsCommonWinRate">Estimated win rate at twice the seat odds.</param>
    /// <param name="HalfAsCommonWinRate">Estimated win rate at half the seat odds.</param>
    public sealed record ArchetypeData(PodArchetype Archetype, double SeatShare, int GamesPresent, double WinRate,
        Interval WinRateInterval, int WinAttemptLosses, int DamageLosses,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? TwiceAsCommonWinRate,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? HalfAsCommonWinRate);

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
