using System.Text.RegularExpressions;
using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Loading;
using DeckFlow.Core.Manabase;
using DeckFlow.Core.Models;
using DeckFlow.Core.Parsing;
using DeckFlow.Web.Services.Manabase;
using DeckFlow.Web.Services.Scryfall;

using static DeckFlow.Core.Goldfish.GoldfishComboResult;

namespace DeckFlow.Web.Services.Goldfish;

/// <summary>Loads and profiles cards using shared deck and Scryfall services.</summary>
/// <param name="loader">Deck source loader.</param>
/// <param name="resolver">Throttled Scryfall resolver.</param>
/// <param name="spellbook">Commander Spellbook lookup.</param>
public sealed class GoldfishPodService(
    IDeckEntryLoader loader, IScryfallCardResolver resolver, ICommanderSpellbookService spellbook) : IGoldfishPodService
{
    private const int MaxDeckSourceChars = 100_000;
    private static readonly Dictionary<string, GoldfishComboResult> ResultKinds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["win the game"] = Win,
        ["wins the game"] = Win,
        ["lose the game"] = Win,
        ["loses the game"] = Win,
        ["infinite damage"] = Win,
        ["infinite lifeloss"] = Win,
        ["infinite life loss"] = Win,
        ["infinite mill"] = Win,
        ["infinite combat"] = Win,
        ["infinite turns"] = Win,
        ["infinite death triggers"] = CreatureDies,
        ["infinite creature sacrifice triggers"] = CreatureDies,
        ["infinite creature ETB"] = CreatureEnters,
        ["infinite creature tokens"] = CreatureEnters,
        ["infinite creature LTB"] = CreatureLeaves,
        ["infinite magecraft triggers"] = SpellCast,
        ["infinite storm count"] = SpellCast,
        ["infinite lifegain"] = LifeGained,
        ["infinite lifegain triggers"] = LifeGained,
        ["infinite card draw"] = CardDraw,
        ["infinite draw triggers"] = CardDrawn,
        ["infinite mana"] = Mana,
        ["infinite colorless mana"] = Mana,
        ["infinite colored mana"] = ColoredMana,
        ["infinite mana of any color"] = ColoredMana,
        ["infinite mana of any colour"] = ColoredMana,
    };

    private static readonly Regex SymbolMana = new(
        @"^infinite (?<symbols>(?:\{[WUBRGC]\}\s*)+) mana$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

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
        if (deckSources.Count != 4)
        {
            throw new ArgumentException("A goldfish table needs four decks.", nameof(deckSources));
        }

        string[] positions = ["first", "second", "third", "fourth"];
        var prepared = new List<GoldfishPreparedDeck>(4);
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
        var seats = report.Seats.Select((seat, position) => seat with
        {
            Position = position + 1,
            Name = string.Join(" and ", decks[position].Commanders.Select(card => card.Name)),
            ReadShare = decks[position].Coverage.Share,
        }).ToArray();
        return new GoldfishTableResult(report with { Seed = options.Seed, Seats = seats },
            warnings.Distinct().ToArray());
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
        var deckNames = deckCards.Select(card => card.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var groups = (comboResult?.IncludedCombos ?? []).Select(combo =>
        {
            var names = combo.CardNames.Select(name =>
                !string.IsNullOrWhiteSpace(name) && index.TryResolve(name, out var card) ? card!.Name : name).ToArray();
            string? reason = combo.HasTemplatePieces || names.Length == 0 || names.Any(string.IsNullOrWhiteSpace)
                ? "needs a card that is not named"
                : names.Length > 4 ? "more than four cards"
                : names.Any(name => !deckNames.Contains(name) || !index.TryResolve(name, out _)) ? "a piece is not in the deck"
                : null;
            return (Names: names, Reason: reason, Results: combo.Results);
        }).GroupBy(combo => string.Join("\0", combo.Names.Order(StringComparer.OrdinalIgnoreCase)),
            StringComparer.OrdinalIgnoreCase);

        var combos = new List<GoldfishCombo>();
        var skipped = new List<GoldfishSkippedCombo>();
        foreach (var group in groups)
        {
            var names = group.First().Names;
            string? reason = group.First().Reason;
            var valid = group.Where(combo => combo.Reason is null).ToArray();
            if (valid.Length > 0)
            {
                GoldfishComboResult results = None;
                string? payoffResult = null;
                foreach (string result in valid.SelectMany(combo => combo.Results))
                {
                    GoldfishComboResult kind = ClassifyResult(result);
                    results |= kind;
                    if ((kind & ~(Win | CreatureLeaves)) != None)
                    {
                        payoffResult ??= result.ToLowerInvariant();
                    }
                }

                var combo = new GoldfishCombo(names, results);
                if (results.HasFlag(Win) || (payoffResult is not null && combo.HasPayoff(deckCards)))
                {
                    combos.Add(combo);
                    continue;
                }

                reason = payoffResult is null ? "the result is not one the simulator can win with"
                    : $"no payoff in the deck for {payoffResult}";
            }

            skipped.Add(new GoldfishSkippedCombo(names, reason!));
        }

        return new GoldfishPreparedDeck(combos.Count == 0 ? deck : new GoldfishDeck(deck.Commanders, deck.Library, combos), warnings, skipped);
    }

    private static bool IsBoard(DeckEntry entry, string board) =>
        string.Equals(entry.Board, board, StringComparison.OrdinalIgnoreCase);

    private static GoldfishComboResult ClassifyResult(string result)
    {
        result = result.Trim();
        if (result.StartsWith("Near-infinite ", StringComparison.OrdinalIgnoreCase))
        {
            result = result["Near-".Length..];
        }

        if (result.Contains("self-mill", StringComparison.OrdinalIgnoreCase)
            || result.StartsWith("you lose", StringComparison.OrdinalIgnoreCase)
            || result.Contains("target opponent", StringComparison.OrdinalIgnoreCase)
            || result.Contains("one opponent", StringComparison.OrdinalIgnoreCase)
            || result.Contains("an opponent", StringComparison.OrdinalIgnoreCase))
        {
            return None;
        }

        if (ResultKinds.TryGetValue(result, out var kind))
        {
            return kind;
        }

        Match mana = SymbolMana.Match(result);
        if (mana.Success)
        {
            return mana.Groups["symbols"].Value.Any(symbol => "WUBRGwubrg".Contains(symbol)) ? ColoredMana : Mana;
        }

        return ResultKinds.Any(entry => entry.Value == Win
            && result.Contains(entry.Key, StringComparison.OrdinalIgnoreCase)) ? Win : None;
    }
}
