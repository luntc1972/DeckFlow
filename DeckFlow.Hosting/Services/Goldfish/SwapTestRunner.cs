using DeckFlow.Core.Analysis;
using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Goldfish.Swaps;
using DeckFlow.Core.Manabase;
using InteractionCard = DeckFlow.Core.Goldfish.Swaps.InteractionCard;

namespace DeckFlow.Web.Services.Goldfish;

/// <summary>Measures prepared decks and supplies card and interaction evidence to the swap verdict rules.</summary>
/// <param name="interaction">Interaction summarizer for the current deck and each variant.</param>
public sealed class SwapTestRunner(ISwapInteractionService interaction) : ISwapTestRunner
{
    /// <inheritdoc />
    public SwapTestReport Run(PreparedSwapTest prepared, int bracket, int seed,
        IReadOnlyDictionary<string, (InteractionJob Jobs, InteractionTarget Hits)>? ownerCorrections = null,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? tutorTargets = null,
        CancellationToken cancellationToken = default) =>
        Run(prepared, bracket, seed, SwapTester.ScreenGamesPerBatch, SwapTester.ConfirmGamesPerBatch,
            ownerCorrections, tutorTargets, cancellationToken);

    /// <summary>Coordinates the original and replacement deck simulations.</summary>
    internal SwapTestReport Run(PreparedSwapTest prepared, int bracket, int seed, int screenGamesPerBatch,
        int confirmGamesPerBatch,
        IReadOnlyDictionary<string, (InteractionJob Jobs, InteractionTarget Hits)>? ownerCorrections = null,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? tutorTargets = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var current = prepared.Current;
        var before = interaction.Summarize(current.Entries, bracket, ownerCorrections);
        var variants = prepared.Variants.Select(variant =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var after = interaction.Summarize(variant.Entries, bracket, ownerCorrections);
            var swaps = ChangedSwaps(variant).ToArray();
            var outgoing = swaps.Select(swap => FindInteraction(before, swap.Out)).OfType<InteractionCard>().ToArray();
            var incoming = swaps.Select(swap => FindInteraction(after, swap.In)).OfType<InteractionCard>().ToArray();
            var candidate = SwapVariant.ForPreparedReplacement(variant.Id, current.Deck, variant.Deck,
                swaps.Select(swap => (swap.Out, swap.In)).ToArray()) with
            {
                LosesInteraction = SwapVerdictRules.UncoveredInteraction(outgoing, incoming).Count > 0,
            };
            return (Variant: variant, After: after, Candidate: candidate, Swaps: swaps);
        }).ToArray();
        var result = SwapTester.Run(current.Deck, variants.Select(variant => variant.Candidate).ToArray(), bracket, seed,
            screenGamesPerBatch, confirmGamesPerBatch, cancellationToken);
        var beforeCombos = UnsupportedCombos(current);
        ComboOddsResult? beforeOdds = null;
        var targets = tutorTargets?.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase)
            ?? new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        var commanderTexts = current.Entries.Where(entry => entry.IsCommander)
            .SelectMany(entry => OracleTexts(entry.Card)).ToArray();
        var reports = new List<SwapTestVariantReport>();
        foreach (var (variant, after, _, swaps) in variants)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var afterCombos = UnsupportedCombos(variant);
            var pieces = beforeCombos.Concat(afterCombos).SelectMany(combo => combo)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var outgoing = swaps.Select(swap => CardFacts(swap.Out, current, before, pieces, targets)).ToArray();
            var incoming = swaps.Select(swap => CardFacts(swap.In, variant, after, pieces, targets)).ToArray();

            result.Confirmed.TryGetValue(variant.Id, out var measured);
            var evidence = new SwapEvidence(outgoing, incoming, measured, null, before, after,
                pieces.Count > 0, commanderTexts, result.HeadlineTurn);
            if (measured is not null && !SwapVerdictRules.InvolvesUnsupportedCombo(evidence))
            {
                evidence = evidence with
                {
                    Unfavourable = ConfirmUnfavourable(current.Deck, variant, result,
                        bracket, seed, confirmGamesPerBatch, cancellationToken),
                };
            }
            var answer = SwapVerdictRules.Decide(evidence);
            if (measured is not null && answer.Verdict is (SwapVerdict.Change or SwapVerdict.FasterYourCall))
            {
                var outgoingNames = swaps.Select(swap => swap.Out).ToArray();
                if (SwapTester.ContributionBaseline(current.Deck, outgoingNames) is { } baseline)
                {
                    var contribution = SwapTester.MeasureContribution(current.Deck, variant.Deck, baseline,
                        result.HeadlineTurn, bracket, seed, confirmGamesPerBatch, cancellationToken);
                    string reason = SwapReason.Contribution(outgoingNames, swaps.Select(swap => swap.In).ToArray(), contribution);
                    answer = answer with { Reasons = [answer.Reasons[0], reason, .. answer.Reasons.Skip(1)] };
                }
            }

            SwapComboOdds? odds = null;
            if (answer.Verdict == SwapVerdict.CannotTell && SwapVerdictRules.InvolvesUnsupportedCombo(evidence))
            {
                beforeOdds ??= MeasureOdds(current, beforeCombos, targets, seed);
                odds = new(beforeOdds, MeasureOdds(variant, afterCombos, targets, seed),
                    ExceptCombos(afterCombos, beforeCombos), ExceptCombos(beforeCombos, afterCombos));
            }

            reports.Add(new(variant.Id, variant.Swaps, answer, result.Screened[variant.Id], measured, after)
            {
                ComboOdds = odds,
            });
        }

        return new(result.HeadlineTurn, result.OpponentDelay, before, reports.AsReadOnly());
    }

    /// <summary>Rechecks swaps whose initial results indicated a disadvantage.</summary>
    internal static SwapMeasurement? ConfirmUnfavourable(GoldfishDeck current, PreparedVariant variant,
        SwapTestResult result, int bracket, int seed, int gamesPerBatch, CancellationToken cancellationToken)
    {
        var swaps = ChangedSwaps(variant).ToArray();
        var highCurrent = ApproximateRange.Shift(current,
            swaps.Select(swap => swap.Out).ToHashSet(StringComparer.OrdinalIgnoreCase), high: true);
        var lowVariant = ApproximateRange.Shift(variant.Deck,
            swaps.Select(swap => swap.In).ToHashSet(StringComparer.OrdinalIgnoreCase), high: false);
        // Shift returns the original deck when none of the selected cards has an approximate reading.
        return ReferenceEquals(current, highCurrent) && ReferenceEquals(variant.Deck, lowVariant)
            ? null
            : SwapTester.Confirm(highCurrent, new SwapVariant(variant.Id, lowVariant), result.HeadlineTurn,
                result.OpponentDelay, bracket, seed, gamesPerBatch, cancellationToken);
    }

    /// <summary>Identifies the substitutions that changed the deck.</summary>
    private static IEnumerable<CardSwap> ChangedSwaps(PreparedVariant variant) =>
        variant.Swaps.Where(swap => !string.Equals(swap.Out, swap.In, StringComparison.OrdinalIgnoreCase));

    /// <summary>Lists catalog combinations the simulator cannot execute.</summary>
    private static IReadOnlyList<IReadOnlyList<string>> UnsupportedCombos(PreparedVariant variant)
    {
        return variant.SkippedCombos.Where(combo => combo.NoSupportedPayoff)
            .Select(combo => combo.CardNames).ToArray();
    }

    /// <summary>Finds the combos present in one list but absent from the other.</summary>
    private static IReadOnlyList<IReadOnlyList<string>> ExceptCombos(IReadOnlyList<IReadOnlyList<string>> combos,
        IReadOnlyList<IReadOnlyList<string>> other)
    {
        var otherSets = other.Select(combo => combo.ToHashSet(StringComparer.OrdinalIgnoreCase)).ToArray();
        return combos.Where(combo => !otherSets.Any(set => set.SetEquals(combo))).ToArray();
    }

    /// <summary>Estimates combo access for the comparison.</summary>
    private static ComboOddsResult MeasureOdds(PreparedVariant variant, IReadOnlyList<IReadOnlyList<string>> combos,
        IReadOnlyDictionary<string, IReadOnlyList<string>> targets, int seed)
    {
        var cards = variant.Deck.Commanders.Concat(variant.Deck.Library)
            .ToLookup(card => card.Name, StringComparer.OrdinalIgnoreCase);
        var tutors = variant.Entries.Select(entry => entry.Card)
            .Where(card => cards.Contains(card.Name) &&
                (cards[card.Name].Any(profile => profile.SearchFromReading)
                    || IsTutor(card, targets, cards[card.Name].Any(profile => !profile.IsLand))))
            .Select(card => card.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        return ComboOdds.Measure(variant.Deck, combos, tutors, targets, seed);
    }

    /// <summary>Collects the interaction affected by the replacements.</summary>
    private static InteractionCard? FindInteraction(InteractionSummary summary, string name) =>
        summary.Cards.FirstOrDefault(card => string.Equals(card.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Extracts the card facts used to compare interaction.</summary>
    private static SwapCardFacts CardFacts(string name, PreparedVariant variant, InteractionSummary summary,
        IReadOnlySet<string> pieces,
        IReadOnlyDictionary<string, IReadOnlyList<string>> targets)
    {
        var card = variant.Deck.Commanders.Concat(variant.Deck.Library)
            .First(card => string.Equals(card.Name, name, StringComparison.OrdinalIgnoreCase));
        var data = variant.Entries.First(entry => string.Equals(entry.Card.Name, name, StringComparison.OrdinalIgnoreCase)).Card;
        string type = data.TypeLine ?? string.Empty;
        return new(name, card.ReadingStatus, card.Lines.Where(line => line.NeedsReading).Select(line => line.Text).ToArray(),
            card.SearchFromReading || IsTutor(data, targets),
            pieces.Contains(name),
            FindInteraction(summary, name),
            card.IsLand, card.ManaValue, type)
        {
            Estimates = GoldfishReadingDescription.DescribeEstimates(card),
            OracleText = string.Join("\n", OracleTexts(data))
        };
    }

    /// <summary>Checks the card’s printed abilities for a supported search.</summary>
    private static bool IsTutor(ScryfallCardData card, IReadOnlyDictionary<string, IReadOnlyList<string>> targets,
        bool allowDetectedTutor = true) =>
        targets.ContainsKey(card.Name) || (allowDetectedTutor && IsTutor(card));

    /// <summary>Recognizes tutor wording in a line of rules text.</summary>
    private static bool IsTutor(ScryfallCardData card)
    {
        string type = card.TypeLine ?? string.Empty;
        var texts = OracleTexts(card);
        return DeckStatClassifier.IsTutorCard(type, texts) && !texts.Any(text => DeckStatClassifier.IsRampCard(type, text));
    }

    /// <summary>Enumerates the relevant faces’ rules text for classification.</summary>
    private static IReadOnlyList<string> OracleTexts(ScryfallCardData card) =>
        CardFaceOracleTexts.From(card) is { Count: > 0 } faces ? faces : [card.OracleText ?? string.Empty];
}
