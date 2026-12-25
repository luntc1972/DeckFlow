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

        if (options.RivalDelay is < 0 or > 8)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Rival delay must be between 0 and 8.");
        }

        PodProfile[] profiles = options.Brackets.Select(PodProfile.ForBracket).ToArray();
        PodResult solo = Simulate(deck, options, null, cancellationToken);
        int delay = options.RivalDelay ?? 0;
        var pods = profiles.Select(profile => Simulate(deck, options, profile, cancellationToken, solo, delay)).ToArray();
        PodResult[] pacePods = options.RivalDelay.HasValue ? [] : new[] { 2, 4 }
            .SelectMany(pace => profiles.Select(profile => Simulate(deck, options, profile, cancellationToken, solo, pace)))
            .ToArray();

        var report = new GoldfishReport(solo, pods, deck.UnmodelledCardNames, deck.Coverage, pacePods, delay);
        return deck.Commanders.Concat(deck.Library).Any(card => card.Effects.Any(effect => effect.Kind == GoldfishCard.EffectKind.Proliferate))
            ? new GoldfishReport(solo, pods, deck.UnmodelledCardNames, deck.Coverage, pacePods, delay)
            { Assumptions = report.Assumptions + " Proliferate does not model loyalty counters." }
            : report;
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
        var baseline = Run(deck, options with { RivalDelay = options.RivalDelay ?? 0 }, cancellationToken);
        var aiCards = application.Deck.Commanders.Concat(application.Deck.Library)
            .Where(card => card.Lines.Any(line => line.Status == GoldfishLineStatus.AiRead))
            .ToArray();
        int aiReadFullCopies = aiCards.Count(card => !card.IsLand && card.ReadingStatus == GoldfishCardStatus.Full);
        report.ReadingComparison = new(
            baseline.Solo.WinRate,
            Array.AsReadOnly(baseline.Pods.Select(pod => pod.WinRate).ToArray()),
            Array.AsReadOnly(application.AppliedReadings.Select(GoldfishReadingDescription.Describe).ToArray()),
            Array.AsReadOnly(aiCards.Select(card => card.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()),
            report.Coverage.FullCopies - aiReadFullCopies);
        return report;
    }

    private static PodResult Simulate(
        GoldfishDeck deck, GoldfishOptions options, PodProfile? profile, CancellationToken cancellationToken, PodResult? solo = null, int delay = 0)
    {
        var statistics = new GoldfishStatistics();
        var clocks = new int[PodRules.TurnLimit + 2];
        for (int i = 0; i < options.Games; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var game = new GoldfishGame(deck, profile, options.Seed, i, statistics, rivalDelay: delay);
            game.Play();
            if (profile is not null)
            {
                var passive = new GoldfishGame(null, profile, options.Seed, i, null, rivalDelay: delay);
                passive.Play();
                clocks[passive.Result == GoldfishStatistics.Outcome.RivalWin ? passive.Turn : PodRules.TurnLimit + 1]++;
            }
        }

        double? clock = profile is null ? null : GoldfishStatistics.Quantile(clocks, options.Games, .5);
        double? soloWinRateByPodClock = clock is { } turn ? SoloWinRateAtClock(solo!.CumulativeWins, turn) : null;
        return new PodResult(profile?.Bracket, statistics, clock, soloWinRateByPodClock, delay);
    }

    internal static double SoloWinRateAtClock(IReadOnlyList<double> cumulativeWins, double clock) =>
        cumulativeWins[Math.Min((int)clock, cumulativeWins.Count) - 1];
}
