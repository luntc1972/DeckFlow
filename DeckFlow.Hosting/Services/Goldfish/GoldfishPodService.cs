using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Core.Loading;
using DeckFlow.Core.Manabase;
using DeckFlow.Core.Models;
using DeckFlow.Core.Parsing;

namespace DeckFlow.Web.Services.Goldfish;

/// <summary>Loads and profiles cards using shared deck and Scryfall services.</summary>
/// <param name="loader">Deck source loader.</param>
/// <param name="resolver">Throttled Scryfall resolver.</param>
/// <param name="spellbook">Commander Spellbook lookup.</param>
public sealed class GoldfishPodService(
    IDeckEntryLoader loader, IScryfallCardResolver resolver, ICommanderSpellbookService spellbook) : IGoldfishPodService
{
    private const int MaxDeckSourceChars = 100_000;
    /// <inheritdoc />
    public async Task<GoldfishPodResult> RunAsync(string deckSource, GoldfishOptions options, string? commander = null,
        CancellationToken cancellationToken = default, GoldfishReadingResult? readings = null)
    {
        var prepared = await PrepareAsync(deckSource, commander, cancellationToken).ConfigureAwait(false);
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
        CancellationToken cancellationToken = default)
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
                prepared.Add(await PrepareDeckAsync(deckSources[seat], null, true, cancellationToken).ConfigureAwait(false));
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
        CancellationToken cancellationToken = default) =>
        PrepareDeckAsync(deckSource, commander, false, cancellationToken);

    private async Task<GoldfishPreparedDeck> PrepareDeckAsync(string deckSource, string? commander, bool tableDeck,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(deckSource))
        {
            throw new InvalidOperationException("Enter a deck URL or paste a deck list.");
        }

        if (deckSource.Length > MaxDeckSourceChars)
        {
            throw new InvalidOperationException("That deck input is too large to classify.");
        }

        DeckSourceLoadResult load;
        try
        {
            load = await loader.LoadFromSourceAsync(deckSource, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }
        catch (DeckParseException exception)
        {
            throw new InvalidOperationException(exception.Message, exception);
        }

        if (load.Entries.Count == 0)
        {
            throw new InvalidOperationException("That deck looks empty.");
        }

        var entries = CommanderInference.ReflagInferredCommanders(load.Entries)
            .Where(entry => !entry.IsNonDeckCard && (IsBoard(entry, "mainboard") || IsBoard(entry, "commander")))
            .ToList();
        if (!string.IsNullOrWhiteSpace(commander))
        {
            int selected = entries.FindIndex(entry => string.Equals(entry.Name, commander.Trim(),
                StringComparison.OrdinalIgnoreCase));
            if (selected < 0)
            {
                throw new InvalidOperationException($"Commander '{commander}' was not found in the deck.");
            }

            for (int i = 0; i < entries.Count; i++)
            {
                entries[i] = entries[i] with { Board = i == selected ? "commander" : "mainboard" };
            }
        }

        if (!entries.Any(entry => IsBoard(entry, "commander")))
        {
            string guidance = tableDeck ? "Mark the commander in the deck list." : "Specify one with --commander or mark it in the deck list.";
            throw new InvalidOperationException($"A goldfish deck needs one or two commanders. {guidance}");
        }

        var warnings = new List<string>();
        if (!string.IsNullOrWhiteSpace(load.FallbackNotice))
        {
            warnings.Add(load.FallbackNotice);
        }

        var cards = await ScryfallCollectionResolver.ResolveCardsAsync(entries, resolver.ExecuteCollectionAsync,
            "goldfish deck loading", cancellationToken).ConfigureAwait(false);
        var index = new ScryfallCardNameIndex();
        foreach (var card in cards)
        {
            index.Add(ScryfallCardDataMapper.ToCardData(card));
        }

        var missing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var resolved = new List<DeckCardEntry>();
        var known = new List<DeckEntry>();
        foreach (var entry in entries)
        {
            bool isCommander = IsBoard(entry, "commander");
            index.TryResolve(entry.Name, entry.SetCode, entry.CollectorNumber, out var card);
            if (card is null && !missing.Contains(entry.Name))
            {
                var fallback = await resolver.SearchFallbackCardAsync(entry.Name, cancellationToken).ConfigureAwait(false);
                if (fallback is not null)
                {
                    card = ScryfallCardDataMapper.ToCardData(fallback);
                    index.Add(card);
                }
            }

            if (card is null)
            {
                if (isCommander)
                {
                    throw new InvalidOperationException($"Could not resolve commander '{entry.Name}'.");
                }

                if (missing.Add(entry.Name))
                {
                    warnings.Add($"Could not resolve '{entry.Name}'. It counts as a blank draw.");
                }

                // Keep unreadable cards in the library so they still affect draw odds.
                card = new ScryfallCardData { Name = entry.Name };
            }
            else
            {
                known.Add(entry);
            }

            resolved.Add(new DeckCardEntry
            {
                Card = card,
                IsCommander = isCommander,
                Quantity = entry.Quantity,
            });
        }

        var comboResult = await spellbook.FindCombosAsync(known, cancellationToken).ConfigureAwait(false);
        if (comboResult is null)
        {
            warnings.Add("Combo lookup was unavailable. The simulation ran without listed combos.");
        }

        GoldfishDeck deck = GoldfishCardProfiler.Profile(resolved);
        var deckCards = deck.Commanders.Concat(deck.Library).ToArray();
        var (combos, skipped) = GoldfishComboBuilder.Build(comboResult, deckCards, index);

        return new GoldfishPreparedDeck(combos.Count == 0 ? deck : new GoldfishDeck(deck.Commanders, deck.Library, combos), warnings, skipped);
    }

    private static bool IsBoard(DeckEntry entry, string board) =>
        string.Equals(entry.Board, board, StringComparison.OrdinalIgnoreCase);
}
