using DeckFlow.Core.Analysis;
using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Goldfish.Swaps;
using DeckFlow.Core.Manabase;

namespace DeckFlow.Web.Services.Goldfish;

/// <summary>Measures prepared decks and supplies card and interaction evidence to the swap verdict rules.</summary>
/// <param name="interaction">Interaction summarizer for the current deck and each variant.</param>
public sealed class SwapTestRunner(ISwapInteractionService interaction) : ISwapTestRunner
{
    /// <inheritdoc />
    public SwapTestReport Run(PreparedSwapTest prepared, int bracket, int seed,
        IReadOnlyDictionary<string, (InteractionJob Jobs, InteractionTarget Hits)>? ownerCorrections = null,
        CancellationToken cancellationToken = default) =>
        Run(prepared, bracket, seed, SwapTester.ScreenGamesPerBatch, SwapTester.ConfirmGamesPerBatch,
            ownerCorrections, cancellationToken);

    internal SwapTestReport Run(PreparedSwapTest prepared, int bracket, int seed, int screenGamesPerBatch,
        int confirmGamesPerBatch,
        IReadOnlyDictionary<string, (InteractionJob Jobs, InteractionTarget Hits)>? ownerCorrections = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var current = prepared.Current;
        var variants = prepared.Variants.Select(variant => new SwapVariant(variant.Id, variant.Deck)).ToArray();
        var result = SwapTester.Run(current.Deck, variants, bracket, seed, screenGamesPerBatch,
            confirmGamesPerBatch, cancellationToken);
        var before = interaction.Summarize(current.Entries, bracket, ownerCorrections);
        var beforePieces = UnsupportedPieces(current);
        var commanderTexts = current.Entries.Where(entry => entry.IsCommander)
            .SelectMany(entry => OracleTexts(entry.Card)).ToArray();
        var reports = new List<SwapTestVariantReport>();
        foreach (var variant in prepared.Variants)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var after = interaction.Summarize(variant.Entries, bracket, ownerCorrections);
            var afterPieces = UnsupportedPieces(variant);
            var outgoing = variant.Swaps.Select(swap => CardFacts(swap.Out, current, before, beforePieces, afterPieces)).ToArray();
            var incoming = variant.Swaps.Select(swap => CardFacts(swap.In, variant, after, beforePieces, afterPieces)).ToArray();

            result.Confirmed.TryGetValue(variant.Id, out var measured);
            var unfavourable = measured is null ? null : ConfirmUnfavourable(current.Deck, variant, result,
                bracket, seed, confirmGamesPerBatch, cancellationToken);

            var evidence = new SwapEvidence(outgoing, incoming, measured, unfavourable, before, after,
                beforePieces.Count > 0, afterPieces.Count > 0, commanderTexts, result.HeadlineTurn);
            reports.Add(new(variant.Id, variant.Swaps, SwapVerdictRules.Decide(evidence), result.Screened[variant.Id],
                measured, after));
        }

        return new(result.HeadlineTurn, result.OpponentDelay, before, reports.AsReadOnly());
    }

    internal static SwapMeasurement? ConfirmUnfavourable(GoldfishDeck current, PreparedVariant variant,
        SwapTestResult result, int bracket, int seed, int gamesPerBatch, CancellationToken cancellationToken)
    {
        var highCurrent = ApproximateRange.Shift(current,
            variant.Swaps.Select(swap => swap.Out).ToHashSet(StringComparer.OrdinalIgnoreCase), high: true);
        var lowVariant = ApproximateRange.Shift(variant.Deck,
            variant.Swaps.Select(swap => swap.In).ToHashSet(StringComparer.OrdinalIgnoreCase), high: false);
        // Shift returns the original deck when none of the selected cards has an approximate reading.
        return ReferenceEquals(current, highCurrent) && ReferenceEquals(variant.Deck, lowVariant)
            ? null
            : SwapTester.Confirm(highCurrent, new SwapVariant(variant.Id, lowVariant), result.HeadlineTurn,
                result.OpponentDelay, bracket, seed, gamesPerBatch, cancellationToken, includeHealth: false);
    }

    private static HashSet<string> UnsupportedPieces(PreparedVariant variant) =>
        variant.SkippedCombos.Where(combo => combo.NoSupportedPayoff).SelectMany(combo => combo.CardNames)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static SwapCardFacts CardFacts(string name, PreparedVariant variant, InteractionSummary summary,
        IReadOnlySet<string> beforePieces, IReadOnlySet<string> afterPieces)
    {
        var card = variant.Deck.Commanders.Concat(variant.Deck.Library)
            .First(card => string.Equals(card.Name, name, StringComparison.OrdinalIgnoreCase));
        var data = variant.Entries.First(entry => string.Equals(entry.Card.Name, name, StringComparison.OrdinalIgnoreCase)).Card;
        string type = data.TypeLine ?? string.Empty;
        var texts = OracleTexts(data);
        return new(name, card.ReadingStatus, card.Lines.Where(line => line.NeedsReading).Select(line => line.Text).ToArray(),
            DeckStatClassifier.IsTutorCard(type, texts) && !texts.Any(text => DeckStatClassifier.IsRampCard(type, text)),
            beforePieces.Contains(name) || afterPieces.Contains(name),
            summary.Cards.FirstOrDefault(entry => string.Equals(entry.Name, name, StringComparison.OrdinalIgnoreCase)),
            card.IsLand, card.ManaValue, type);
    }

    private static IReadOnlyList<string> OracleTexts(ScryfallCardData card) =>
        CardFaceOracleTexts.From(card) is { Count: > 0 } faces ? faces : [card.OracleText ?? string.Empty];
}
