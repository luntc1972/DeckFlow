namespace DeckFlow.Core.Goldfish;

/// <summary>Runs reproducible Commander goldfish games.</summary>
public static class GoldfishSimulator
{
    /// <summary>Simulates solo games, bracket games and passive pod clocks.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Games or a requested bracket is out of range.</exception>
    /// <exception cref="OperationCanceledException">The cancellation token was canceled.</exception>
    public static GoldfishReport Run(GoldfishDeck deck, GoldfishOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(deck);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.Brackets);
        if (options.Games is < 100 or > 20_000)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Games must be between 100 and 20,000.");
        }

        PodProfile[] profiles = options.Brackets.Select(PodProfile.ForBracket).ToArray();
        PodResult solo = Simulate(deck, options, null, cancellationToken);
        var pods = new PodResult[profiles.Length];
        for (int i = 0; i < pods.Length; i++)
        {
            pods[i] = Simulate(deck, options, profiles[i], cancellationToken);
        }

        var report = new GoldfishReport(solo, pods, deck.UnmodelledCardNames, deck.Coverage);
        return deck.Commanders.Concat(deck.Library).Any(card => card.Effects.Any(effect => effect.Kind == GoldfishCard.EffectKind.Proliferate))
            ? new GoldfishReport(solo, pods, deck.UnmodelledCardNames, deck.Coverage)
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
        var baseline = Run(deck, options, cancellationToken);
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
        GoldfishDeck deck, GoldfishOptions options, PodProfile? profile, CancellationToken cancellationToken)
    {
        var statistics = new GoldfishStatistics();
        var clocks = new int[PodRules.TurnLimit + 2];
        for (int i = 0; i < options.Games; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var game = new GoldfishGame(deck, profile, options.Seed, i, statistics);
            game.Play();
            if (profile is not null)
            {
                var passive = new GoldfishGame(null, profile, options.Seed, i, null);
                passive.Play();
                clocks[passive.Result == GoldfishStatistics.Outcome.RivalWin ? passive.Turn : PodRules.TurnLimit + 1]++;
            }
        }

        return new PodResult(profile?.Bracket, statistics,
            profile is null ? null : GoldfishStatistics.Quantile(clocks, options.Games, .5));
    }
}
