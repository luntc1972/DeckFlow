namespace DeckFlow.Core.Goldfish;

/// <summary>Runs reproducible Commander goldfish games.</summary>
public static class GoldfishSimulator
{
    /// <summary>Simulates solo games, bracket games and passive pod clocks.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Games, a requested bracket, or the rival delay is out of range.</exception>
    /// <exception cref="OperationCanceledException">The cancellation token was canceled.</exception>
    public static GoldfishReport Run(GoldfishDeck deck, GoldfishOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(deck);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.Brackets);
        if (options.Games is < GoldfishOptions.MinimumGames or > GoldfishOptions.MaximumGames)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Games must be between 100 and 20,000.");
        }

        ValidateFirstGame(options);

        if (options.RivalDelay is < 0 or > 8)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Rival delay must be between 0 and 8.");
        }

        var namedPod = options.Pod?.OrderBy(archetype => archetype).ToArray();
        if (namedPod is not null && (namedPod.Length != PodRules.Rivals || namedPod.Any(archetype => !Enum.IsDefined(archetype))))
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Pod must contain three defined archetypes.");
        }

        options = options with { Pod = namedPod };
        PodProfile[] profiles = options.Brackets.Select(PodProfile.ForBracket).ToArray();
        PodResult solo = Simulate(deck, options, null, cancellationToken).Pod;
        int delay = options.RivalDelay ?? 0;
        var brackets = profiles.Select(profile =>
            Simulate(deck, options, profile, cancellationToken, solo, delay, measureWipes: options.Health)).ToArray();
        var pods = brackets.Select(bracket => bracket.Pod).ToArray();
        GoldfishHealth? health = null;
        if (options.Health)
        {
            var (measured, soloWipe) = GoldfishHealthRecorder.Run(deck, options, cancellationToken);
            health = measured with { Wipes = [soloWipe, .. brackets.Select(bracket => bracket.Wipe!)] };
        }

        PodResult[] pacePods = options.RivalDelay.HasValue ? [] : new[] { 2, 4 }
            .SelectMany(pace => profiles.Select(profile => Simulate(deck, options, profile, cancellationToken, solo, pace).Pod))
            .ToArray();

        IReadOnlyList<GoldfishScenarios>? scenarios = null;
        if (deck.Coverage.HasApproximateCards)
        {
            var low = RunScenario(low: true);
            var high = RunScenario(low: false);
            scenarios = Array.AsReadOnly(low.Zip(high, (lowRate, highRate) => new GoldfishScenarios(lowRate, highRate)).ToArray());
        }

        // Runs a scenario using the supplied deck, settings and seed.
        double[] RunScenario(bool low)
        {
            var scenarioDeck = GoldfishScenarios.WithAmounts(deck, low);
            return profiles.Select(profile => Simulate(scenarioDeck, options, profile, cancellationToken, delay: delay).Pod.WinRate).ToArray();
        }

        return new GoldfishReport(solo, pods, deck.UnmodelledCardNames, deck.Coverage, pacePods, delay, namedPod)
        {
            Health = health,
            LearnedPlay = options.Learn ? Learn(deck, options, profiles, cancellationToken) : null,
            Scenarios = scenarios,
            CardRulesHash = deck.CardRules.Hash,
            Assumptions = GoldfishReport.DefaultAssumptions
        };
    }

    /// <summary>Runs a matched comparison when at least one validated reading takes effect.</summary>
    public static GoldfishReport RunWithReadings(GoldfishDeck deck, GoldfishReadingApplication application,
        GoldfishOptions options, CancellationToken cancellationToken = default)
    {
        if (application.AppliedReadings.Count == 0)
        {
            return Run(deck, options, cancellationToken);
        }

        var report = Run(application.Deck, options, cancellationToken);
        var baseline = Run(deck, options with { RivalDelay = options.RivalDelay ?? 0, Health = false, Learn = false }, cancellationToken);
        var aiCards = application.Deck.Commanders.Concat(application.Deck.Library)
            .Where(card => !card.HasApproximateReading && card.Lines.Any(line => line.Status == GoldfishLineStatus.AiRead))
            .ToArray();
        int aiReadFullCopies = aiCards.Count(card => !card.IsLand && card.ReadingStatus == GoldfishCardStatus.Full);
        report.ReadingComparison = new(
            baseline.Solo.WinRate,
            Array.AsReadOnly(baseline.Pods.Select(pod => pod.WinRate).ToArray()),
            Array.AsReadOnly(application.AppliedReadings.Select(GoldfishReadingDescription.Describe).ToArray()),
            Array.AsReadOnly(aiCards.Select(card => card.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()),
            report.Coverage.FullCopies - aiReadFullCopies)
        { AiApproximateCopies = report.Coverage.ApproximateCopies };
        return report;
    }

    /// <summary>Trains the pilot on alternative plays and measures the resulting policy.</summary>
    private static GoldfishLearnReport[] Learn(GoldfishDeck deck, GoldfishOptions options, PodProfile[] profiles,
        CancellationToken token)
    {
        var learning = new GoldfishLearning(deck, options, options.LearnSettings ?? new());
        return profiles.Select(profile => learning.Run(profile.Bracket, token)).ToArray();
    }

    /// <summary>Collects game outcomes for one simulation setting.</summary>
    internal static PodResult SimulateSetting(GoldfishDeck deck, GoldfishOptions options, PodProfile? profile,
        int delay, CancellationToken cancellationToken)
    {
        ValidateFirstGame(options);
        return Simulate(deck, options, profile, cancellationToken, delay: delay).Pod;
    }

    // Record one flag per original game; wipe twins do not add to these statistics.
    /// <summary>Runs paired games under matched random inputs.</summary>
    internal static PodResult SimulatePairedSetting(GoldfishDeck deck, GoldfishOptions options, PodProfile? profile,
        int delay, Memory<bool> recordedWins, int? recordedWinByTurn, CancellationToken cancellationToken) =>
        SimulatePairedSetting(deck, options, profile, delay, recordedWins, recordedWinByTurn, default, cancellationToken);

    /// <summary>Collects paired outcomes for the requested game range.</summary>
    internal static PodResult SimulatePairedSetting(GoldfishDeck deck, GoldfishOptions options, PodProfile? profile,
        int delay, Memory<bool> recordedWins, int? recordedWinByTurn, GoldfishAccessCapture access,
        CancellationToken cancellationToken)
    {
        ValidateFirstGame(options);
        if (recordedWins.Length != options.Games)
        {
            throw new ArgumentException("The outcome buffer must have one slot per game.", nameof(recordedWins));
        }

        return Simulate(deck, options, profile, cancellationToken, delay: delay,
            recordedWins: recordedWins, recordedWinByTurn: recordedWinByTurn, access: access).Pod;
    }

    /// <summary>Validates the starting index before allocating a simulation range.</summary>
    private static void ValidateFirstGame(GoldfishOptions options)
    {
        if (options.FirstGame < 0 || options.FirstGame > int.MaxValue - (options.Games - 1)
            || (options.Learn && options.FirstGame != 0))
        {
            throw new ArgumentOutOfRangeException(nameof(options.FirstGame), "Game numbers must be nonnegative integers and learning must start at zero.");
        }
    }

    /// <summary>Plays the requested trials and aggregates their outcomes.</summary>
    private static (PodResult Pod, GoldfishWipeResult? Wipe) Simulate(
        GoldfishDeck deck, GoldfishOptions options, PodProfile? profile, CancellationToken cancellationToken,
        PodResult? solo = null, int delay = 0, bool measureWipes = false,
        Memory<bool> recordedWins = default, int? recordedWinByTurn = null, GoldfishAccessCapture access = default)
    {
        var statistics = new GoldfishStatistics(recordedWins, recordedWinByTurn, access);
        var wipes = measureWipes ? new GoldfishWipeTally() : null;
        var opponentLineup = new OpponentLineup(profile, options);
        var clocks = new int[PodRules.TurnLimit + 2];
        for (int i = 0; i < options.Games; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int game = options.FirstGame + i;
            var lineup = opponentLineup.Draw(game);
            GoldfishWipeTally.Play(deck, profile, options.Seed, game, statistics, wipes, delay, lineup);
            if (solo is not null)
            {
                var passive = new GoldfishGame(null, profile, options.Seed, game, null, rivalDelay: delay, lineup: lineup);
                passive.Play();
                clocks[passive.Result == GoldfishStatistics.Outcome.RivalWin ? passive.Turn : PodRules.TurnLimit + 1]++;
            }
        }

        double? clock = solo is null ? null : GoldfishStatistics.Quantile(clocks, options.Games, .5);
        double? soloWinRateByPodClock = clock is { } turn ? SoloWinRateAtClock(solo!.CumulativeWins, turn) : null;
        return (new PodResult(profile?.Bracket, statistics, clock, soloWinRateByPodClock, delay, opponentLineup.IsMixed),
            wipes?.Report(profile?.Bracket));
    }

    /// <summary>Stores the opposing seats selected for a trial.</summary>
    internal sealed class OpponentLineup
    {
        private readonly IReadOnlyList<(PodProfile Profile, double Odds)>? _archetypes;
        private readonly PodProfile[]? _namedLineup;
        private readonly int _seed;

        /// <summary>Initializes the lineup from the requested pod composition.</summary>
        internal OpponentLineup(PodProfile? profile, GoldfishOptions options)
        {
            var archetypes = profile is null ? null : PodProfile.ArchetypesForBracket(profile.Bracket);
            _archetypes = archetypes;
            _namedLineup = archetypes is not null && options.Pod is { } pod
                ? pod.Select(archetype => archetypes.Single(entry => entry.Profile.Archetype == archetype).Profile).ToArray()
                : null;
            _seed = options.Seed;
        }

        internal bool IsMixed => _namedLineup is null;

        /// <summary>Samples the opponent profiles used in this matchup.</summary>
        internal PodProfile[]? Draw(int game) =>
            _archetypes is null ? null : DrawLineup(_archetypes, _namedLineup, _seed, game);
    }

    /// <summary>Builds the opponent lineup for a simulated game.</summary>
    internal static PodProfile[] DrawLineup(IReadOnlyList<(PodProfile Profile, double Odds)> archetypes,
        PodProfile[]? namedLineup, int seed, int game)
    {
        Random random = PodRules.Stream(seed, game, PodRules.LineupStream);
        if (namedLineup is not null)
        {
            var shuffled = (PodProfile[])namedLineup.Clone();
            random.Shuffle(shuffled.AsSpan());
            return shuffled;
        }

        var lineup = new PodProfile[PodRules.Rivals];
        for (int seat = 0; seat < lineup.Length; seat++)
        {
            double roll = random.NextDouble();
            foreach (var (profile, odds) in archetypes)
            {
                lineup[seat] = profile;
                roll -= odds;
                if (roll < 0)
                {
                    break;
                }
            }
        }

        return lineup;
    }

    /// <summary>Computes the share of solo trials won by the specified deadline.</summary>
    internal static double SoloWinRateAtClock(IReadOnlyList<double> cumulativeWins, double clock) =>
        cumulativeWins[Math.Min((int)clock, cumulativeWins.Count) - 1];
}
