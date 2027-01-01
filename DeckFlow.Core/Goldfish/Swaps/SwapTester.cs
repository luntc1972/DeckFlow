namespace DeckFlow.Core.Goldfish.Swaps;

/// <summary>Screens and confirms deck variants on matching game numbers.</summary>
public static class SwapTester
{
    /// <summary>Increment when a C# change alters simulation results.</summary>
    private const string SimulatorBaseVersion = "commander-goldfish-3";

    /// <summary>Identifies the simulator and its shipped rules. Change this whenever the same input would give different numbers.</summary>
    public static string SimulatorVersion { get; } = $"{SimulatorBaseVersion}+rules.{GoldfishShippedRules.RulesFingerprint}";

    private const int Batches = 20;
    private const int ScreenFirstGame = 1_000_000;
    internal const int ScreenGamesPerBatch = 200;
    internal const int ConfirmGamesPerBatch = 500;
    private const int MaximumDelay = 8;
    private const int ConfirmationSlots = 5;
    private const int PreferredInteractionLossSlots = 2;

    /// <summary>Screens every variant and confirms up to five on a separate set of games.</summary>
    public static SwapTestResult Run(GoldfishDeck current, IReadOnlyList<SwapVariant> variants, int bracket, int seed,
        CancellationToken ct = default) =>
        Run(current, variants, bracket, seed, ScreenGamesPerBatch, ConfirmGamesPerBatch, ct);

    /// <summary>Runs matched trials for the current deck and each proposed variant.</summary>
    internal static SwapTestResult Run(GoldfishDeck current, IReadOnlyList<SwapVariant> variants, int bracket, int seed,
        int screenGamesPerBatch, int confirmGamesPerBatch, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(variants);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var variant in variants)
        {
            ArgumentNullException.ThrowIfNull(variant);
            ArgumentException.ThrowIfNullOrEmpty(variant.Id);
            ArgumentNullException.ThrowIfNull(variant.Deck);
            if (!ids.Add(variant.Id))
            {
                throw new ArgumentException("Variant IDs must be unique.", nameof(variants));
            }
        }

        var profile = PodProfile.ForBracket(bracket);
        GoldfishDeck[] decks = ComparisonDecks(current, variants);
        var screen = MeasureBatches(decks, null, [0], seed, ScreenFirstGame, screenGamesPerBatch, ct);
        var screenTotals = Pool(screen[0]);
        int turn = HeadlineTurn(screenTotals.CumulativeWins, screenTotals.Games);
        var screened = variants.Select((variant, index) =>
            (variant.Id, Difference: Difference(screen[0], screen[index + 1], pod => pod.CumulativeWins[turn - 1])))
            .ToDictionary(entry => entry.Id, entry => entry.Difference, StringComparer.Ordinal);

        int? delay = null;
        for (int candidate = 0; candidate <= MaximumDelay; candidate++)
        {
            var pod = MeasureBatches([decks[0]], profile, [candidate], seed, ScreenFirstGame, screenGamesPerBatch, ct);
            double wins = pod[0].Sum(batch => Math.Round(batch.WinRate * batch.Games));
            if (10 * wins >= Batches * screenGamesPerBatch)
            {
                delay = candidate;
                break;
            }
        }

        var selected = variants.ToArray();
        if (selected.Length > ConfirmationSlots)
        {
            var ranked = selected.OrderByDescending(variant => screened[variant.Id].Mean).ToArray();
            // Leave room for swaps that preserve interaction, then fill any unused slots by rank.
            var overflow = ranked.Where(variant => variant.LosesInteraction)
                .Skip(PreferredInteractionLossSlots).ToHashSet();
            selected = ranked.OrderBy(overflow.Contains).Take(ConfirmationSlots).ToArray();
        }
        var confirmed = Confirm(current, selected, turn, ConfirmationDelays(delay), profile, seed, confirmGamesPerBatch, ct);
        return new SwapTestResult(turn, delay, screened, confirmed);
    }

    /// <summary>Rechecks a single variant against the original deck under matched conditions.</summary>
    internal static SwapMeasurement Confirm(GoldfishDeck current, SwapVariant variant, int headlineTurn, int? delay,
        int bracket, int seed, int gamesPerBatch, CancellationToken ct) =>
        Confirm(current, [variant], headlineTurn, ConfirmationDelays(delay), PodProfile.ForBracket(bracket),
            seed, gamesPerBatch, ct, includeHealth: false)[variant.Id];

    /// <summary>Measures the change attributable to each card against a shared baseline.</summary>
    internal static SwapContribution MeasureContribution(GoldfishDeck current, GoldfishDeck variant, GoldfishDeck baseline,
        int headlineTurn, int bracket, int seed, int gamesPerBatch, CancellationToken ct)
    {
        var measured = Confirm(baseline, [new("Outgoing", current), new("Incoming", variant)], headlineTurn,
            [], PodProfile.ForBracket(bracket), seed, gamesPerBatch, ct, includeHealth: false, includePairedEvidence: false);
        return new(measured["Outgoing"].Headline, measured["Incoming"].Headline);
    }

    /// <summary>Builds a comparison deck without the outgoing cards’ modeled contribution.</summary>
    internal static GoldfishDeck? ContributionBaseline(GoldfishDeck current, IReadOnlyList<string> outgoing)
    {
        var comparer = StringComparer.OrdinalIgnoreCase;
        if (outgoing.Count == 0 || current.Commanders.Any(card => outgoing.Contains(card.Name, comparer)))
        {
            return null;
        }

        var blank = new GoldfishCard { Name = "", CastingCost = new() { IsPayable = false } };
        var library = current.Library.ToArray();
        foreach (string name in outgoing)
        {
            // Preparation replaces the last copy without moving the other cards.
            int index = Array.FindLastIndex(library, card => comparer.Equals(card.Name, name));
            if (index < 0)
            {
                return null;
            }

            library[index] = blank;
        }

        var remainingNames = current.Commanders.Concat(library.Where(card => !ReferenceEquals(card, blank)))
            .Select(card => card.Name).ToHashSet(comparer);
        var combos = current.Combos.Where(combo => combo.CardNames.All(remainingNames.Contains)).ToArray();
        return new GoldfishDeck(current.Commanders, library, combos);
    }

    /// <summary>Selects opponent timing scenarios around the requested delay.</summary>
    private static int[] ConfirmationDelays(int? delay) => delay is int middle
        ? new[] { 0, Math.Max(0, middle - 2), middle, Math.Min(MaximumDelay, middle + 2) }.Distinct().ToArray()
        : [0];

    /// <summary>Rechecks the selected variants across the confirmation scenarios.</summary>
    private static Dictionary<string, SwapMeasurement> Confirm(GoldfishDeck current, SwapVariant[] variants, int headlineTurn,
        int[] delays, PodProfile profile, int seed, int gamesPerBatch, CancellationToken ct, bool includeHealth = true,
        bool includePairedEvidence = true)
    {
        var confirmed = new Dictionary<string, SwapMeasurement>(StringComparer.Ordinal);
        if (variants.Length == 0)
        {
            return confirmed;
        }

        GoldfishDeck[] decks = ComparisonDecks(current, variants);
        bool[][]? soloWins = includePairedEvidence ? CreateOutcomeBuffers(decks.Length, gamesPerBatch) : null;
        bool[][]? normalPaceWins = includePairedEvidence && delays.Contains(0)
            ? CreateOutcomeBuffers(decks.Length, gamesPerBatch)
            : null;
        int comparisons = variants.Length * (normalPaceWins is null ? 1 : 2);
        var access = includePairedEvidence ? SwapAccessCatalog.Create(current, variants, Batches * gamesPerBatch) : null;
        var solo = MeasureBatches(decks, null, [0], seed, 0, gamesPerBatch, ct, soloWins, headlineTurn, access);
        var pods = MeasureBatches(decks, profile, delays, seed, 0, gamesPerBatch, ct, normalPaceWins);
        var health = new GoldfishHealth?[decks.Length];
        if (includeHealth)
        {
            var healthOptions = new GoldfishOptions
            {
                Games = Batches * gamesPerBatch,
                Seed = seed,
            };
            Parallel.For(0, decks.Length, CreateParallelOptions(ct), index =>
            {
                health[index] = GoldfishHealthRecorder.Run(decks[index], healthOptions, ct).Health;
            });
        }
        var soloBefore = Pool(solo[0]);
        for (int i = 0; i < variants.Length; i++)
        {
            var opponents = delays.Select((rivalDelay, index) =>
                (rivalDelay, Difference(pods[index], pods[(i + 1) * delays.Length + index], pod => pod.WinRate))).ToArray();
            var soloAfter = solo[i + 1];
            bool identicalDeck = ReferenceEquals(current, variants[i].Deck);
            confirmed.Add(variants[i].Id, new SwapMeasurement(
                Difference(solo[0], soloAfter, pod => pod.CumulativeWins[headlineTurn - 1]),
                Difference(solo[0], soloAfter, CappedWinTurn), opponents, health[0], health[i + 1], soloBefore, Pool(soloAfter))
            {
                PairedHeadline = soloWins is null
                    ? null
                    : PairedWinEvidence.FromOutcomes(soloWins[0], soloWins[i + 1], comparisons, identicalDeck,
                        identicalDeck ? new SwapAccessCatalog.Pair() : access?.ForVariant(i)),
                PairedNormalPace = normalPaceWins is null
                    ? null
                    : PairedWinEvidence.FromOutcomes(normalPaceWins[0], normalPaceWins[i + 1], comparisons, identicalDeck),
            });
        }

        return confirmed;
    }

    // Card IDs follow deck slots, which stay aligned when a swap replaces a card.
    /// <summary>Orders the original deck and variants for paired trials.</summary>
    private static GoldfishDeck[] ComparisonDecks(GoldfishDeck current, IReadOnlyList<SwapVariant> variants) =>
        [current with { BreakTiesBySlot = true }, .. variants.Select(variant => variant.Deck with { BreakTiesBySlot = true })];

    /// <summary>Configures cancellation and concurrency for simulation batches.</summary>
    private static ParallelOptions CreateParallelOptions(CancellationToken ct) => new()
    {
        CancellationToken = ct,
        MaxDegreeOfParallelism = Math.Max(1, (int)(Environment.ProcessorCount * 2L / 3)),
    };

    /// <summary>Allocates a per-deck record of wins for the batch.</summary>
    private static bool[][] CreateOutcomeBuffers(int decks, int gamesPerBatch) =>
        Enumerable.Range(0, decks).Select(_ => new bool[Batches * gamesPerBatch]).ToArray();

    /// <summary>Collects results for each deck over the same range of game indices.</summary>
    private static PodResult[][] MeasureBatches(GoldfishDeck[] decks, PodProfile? profile, int[] delays, int seed,
        int firstGame, int gamesPerBatch, CancellationToken ct, bool[][]? recordedWins = null,
        int? recordedWinByTurn = null, SwapAccessCatalog? access = null)
    {
        var results = Enumerable.Range(0, decks.Length * delays.Length).Select(_ => new PodResult[Batches]).ToArray();
        Parallel.For(0, results.Length * Batches, CreateParallelOptions(ct), index =>
        {
            int setting = index / Batches;
            int batch = index % Batches;
            int deck = setting / delays.Length;
            int delay = delays[setting % delays.Length];
            int offset = batch * gamesPerBatch;
            var options = new GoldfishOptions { Games = gamesPerBatch, Seed = seed, FirstGame = firstGame + offset };
            // Workers write disjoint game ranges, preserving pairing even when batches finish out of order.
            results[setting][batch] = recordedWins is not null && delay == 0
                ? GoldfishSimulator.SimulatePairedSetting(decks[deck], options, profile, delay,
                    recordedWins[deck].AsMemory(offset, gamesPerBatch), recordedWinByTurn,
                    access?.Batch(deck, offset, gamesPerBatch) ?? default, ct)
                : GoldfishSimulator.SimulateSetting(decks[deck], options, profile, delay, ct);
        });
        return results;
    }

    /// <summary>Chooses the turn used to headline the comparison.</summary>
    internal static int HeadlineTurn(IReadOnlyList<double> cumulativeWins, int games) =>
        // Use the full turn limit when the current deck never wins so later variant wins count.
        cumulativeWins[^1] == 0
            ? cumulativeWins.Count
            : Enumerable.Range(1, cumulativeWins.Count).MinBy(turn => Math.Abs(2 * cumulativeWins[turn - 1] - games));

    /// <summary>Computes the change in performance relative to the original deck.</summary>
    private static SwapDifference Difference(PodResult[] before, PodResult[] after, Func<PodResult, double> metric) =>
        SwapDifference.From(before.Zip(after, (current, variant) => metric(variant) - metric(current)).ToArray());

    // Each turn's cumulative win fraction removes games from the count still waiting to win.
    /// <summary>Bounds the finish turn so unfinished games remain comparable.</summary>
    private static double CappedWinTurn(PodResult pod) => PodRules.TurnLimit + 1 - pod.CumulativeWins.Sum();

    /// <summary>Combines observations from multiple batches into a single estimate.</summary>
    private static SwapTotals Pool(PodResult[] batches)
    {
        // Recover counts before summing to avoid accumulating roundoff from the reported fractions.
        var cumulativeWins = Enumerable.Range(0, batches[0].CumulativeWins.Count)
            .Select(turn => batches.Sum(batch => Math.Round(batch.CumulativeWins[turn] * batch.Games))).ToArray();
        return new SwapTotals(batches.Sum(batch => batch.Games), Array.AsReadOnly(cumulativeWins),
            (batches.Sum(batch => batch.Wins.Combo), batches.Sum(batch => batch.Wins.Combat),
                batches.Sum(batch => batch.Wins.CommanderDamage), batches.Sum(batch => batch.Wins.Drain)));
    }
}
