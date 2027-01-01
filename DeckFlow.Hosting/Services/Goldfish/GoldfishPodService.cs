using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Integration;

namespace DeckFlow.Web.Services.Goldfish;

/// <summary>Loads and profiles cards using shared deck and Scryfall services.</summary>
/// <param name="cardLoader">Shared deck card loader.</param>
/// <param name="spellbook">Commander Spellbook lookup.</param>
public sealed class GoldfishPodService(
    GoldfishCardLoader cardLoader, ICommanderSpellbookService spellbook) : IGoldfishPodService
{
    /// <inheritdoc />
    public async Task<GoldfishPodResult> RunAsync(string deckSource, GoldfishOptions options, string? commander = null,
        CancellationToken cancellationToken = default, GoldfishReadingResult? readings = null, GoldfishCardRules? cardRules = null)
    {
        var prepared = await PrepareAsync(deckSource, commander, cancellationToken, cardRules).ConfigureAwait(false);
        return await RunAsync(prepared, options, cancellationToken, readings).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<GoldfishPodResult> RunAsync(GoldfishPreparedDeck prepared, GoldfishOptions options,
        CancellationToken cancellationToken = default, GoldfishReadingResult? readings = null)
    {
        var applied = readings is null ? null : GoldfishReadingApplicator.Apply(prepared.Deck, readings);
        var report = await Task.Run(() => applied is null
            ? GoldfishSimulator.Run(prepared.Deck, options, cancellationToken)
            : GoldfishSimulator.RunWithReadings(prepared.Deck, applied, options, cancellationToken),
            cancellationToken).ConfigureAwait(false);
        var warnings = applied is null ? prepared.Warnings : prepared.Warnings.Concat(applied.Warnings).ToArray();
        return new GoldfishPodResult(report, warnings, prepared.SkippedCombos);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<GoldfishPreparedDeck>> PrepareTableAsync(IReadOnlyList<string> deckSources,
        CancellationToken cancellationToken = default, GoldfishCardRules? cardRules = null)
    {
        if (deckSources.Count != TableSimulator.SeatCount)
        {
            throw new ArgumentException("A goldfish table needs four decks.", nameof(deckSources));
        }

        string[] positions = ["first", "second", "third", "fourth"];
        var prepared = new List<GoldfishPreparedDeck>(TableSimulator.SeatCount);
        for (int seat = 0; seat < deckSources.Count; seat++)
        {
            try
            {
                prepared.Add(await PrepareDeckAsync(deckSources[seat], null, true, cardRules, cancellationToken).ConfigureAwait(false));
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                throw new InvalidOperationException($"Could not load the {positions[seat]} deck: {exception.Message}", exception);
            }
        }

        return prepared;
    }

    /// <inheritdoc />
    public async Task<GoldfishTableResult> RunTableAsync(IReadOnlyList<GoldfishPreparedDeck> prepared, TableOptions options,
        CancellationToken cancellationToken = default, IReadOnlyList<GoldfishReadingResult>? readings = null)
    {
        if (readings is not null && readings.Count != prepared.Count)
        {
            throw new ArgumentException("Supply readings for each prepared deck.", nameof(readings));
        }

        var warnings = prepared.SelectMany(deck => deck.Warnings).ToList();
        var decks = new GoldfishDeck[prepared.Count];
        for (int seat = 0; seat < prepared.Count; seat++)
        {
            var deck = prepared[seat].Deck;
            var applied = readings is null ? null : GoldfishReadingApplicator.Apply(deck, readings[seat]);
            decks[seat] = applied?.Deck ?? deck;
            if (applied is not null)
            {
                warnings.AddRange(applied.Warnings);
            }
        }
        var report = await Task.Run(() => TableSimulator.Run(decks, options, cancellationToken), cancellationToken).ConfigureAwait(false);
        return new GoldfishTableResult(report, warnings.Distinct().ToArray());
    }

    /// <inheritdoc />
    public Task<GoldfishPreparedDeck> PrepareAsync(string deckSource, string? commander = null,
        CancellationToken cancellationToken = default, GoldfishCardRules? cardRules = null) =>
        PrepareDeckAsync(deckSource, commander, false, cardRules, cancellationToken);

    /// <summary>Loads and profiles an individual seat’s deck for table simulation.</summary>
    private async Task<GoldfishPreparedDeck> PrepareDeckAsync(string deckSource, string? commander, bool tableDeck,
        GoldfishCardRules? cardRules, CancellationToken cancellationToken)
    {
        var (resolved, known, warnings, index, _) = await cardLoader
            .LoadAsync(deckSource, commander, tableDeck, cancellationToken, cardRules: cardRules).ConfigureAwait(false);
        var comboResult = await spellbook.FindCombosAsync(known.Select(card => card.Entry).ToArray(), cancellationToken)
            .ConfigureAwait(false);
        if (comboResult is null)
        {
            warnings.Add("Combo lookup was unavailable. The simulation ran without listed combos.");
        }

        GoldfishDeck deck = GoldfishCardProfiler.Profile(resolved, cardRules: cardRules);
        var deckCards = deck.Commanders.Concat(deck.Library).ToArray();
        var (combos, skipped) = GoldfishComboBuilder.Build(comboResult, deckCards, index, deck.CardRules, table: tableDeck);

        return new GoldfishPreparedDeck(combos.Count == 0 ? deck : new GoldfishDeck(deck.Commanders, deck.Library, combos, deck.CardRules), warnings, skipped);
    }
}
