using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Loading;
using DeckFlow.Core.Manabase;
using DeckFlow.Core.Models;
using DeckFlow.Core.Parsing;
using DeckFlow.Web.Services.Manabase;
using DeckFlow.Web.Services.Scryfall;

namespace DeckFlow.Web.Services.Goldfish;

/// <summary>Loads and profiles cards using shared deck and Scryfall services.</summary>
/// <param name="loader">Deck source loader.</param>
/// <param name="resolver">Throttled Scryfall resolver.</param>
/// <param name="spellbook">Commander Spellbook lookup.</param>
public sealed class GoldfishPodService(
    IDeckEntryLoader loader, IScryfallCardResolver resolver, ICommanderSpellbookService spellbook) : IGoldfishPodService
{
    private const int MaxDeckSourceChars = 100_000;
    private static readonly string[] WinningResults =
    [
        "win the game", "wins the game", "lose the game", "loses the game",
        "infinite damage", "infinite lifeloss", "infinite life loss", "infinite mill",
        "infinite combat", "infinite turns",
    ];

    /// <inheritdoc />
    public async Task<GoldfishPodResult> RunAsync(string deckSource, GoldfishOptions options, string? commander = null,
        CancellationToken cancellationToken = default)
    {
        var loaded = await LoadDeckAsync(deckSource, commander, cancellationToken).ConfigureAwait(false);
        var report = await Task.Run(() => GoldfishSimulator.Run(loaded.Deck, options, cancellationToken),
            cancellationToken).ConfigureAwait(false);
        return new GoldfishPodResult(report, loaded.Warnings, loaded.SkippedCombos);
    }

    private async Task<(GoldfishDeck Deck, IReadOnlyList<string> Warnings, int SkippedCombos)> LoadDeckAsync(
        string deckSource, string? commander, CancellationToken cancellationToken)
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
            throw new InvalidOperationException("A goldfish deck needs one or two commanders. Specify one with --commander or mark it in the deck list.");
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

        var combos = new List<GoldfishCombo>();
        int skippedCombos = 0;
        foreach (var combo in comboResult?.IncludedCombos ?? [])
        {
            if (combo.HasTemplatePieces || combo.CardNames.Count is < 1 or > 4 || !combo.Results.Any(IsWin)
                || combo.CardNames.Any(name => !index.TryResolve(name, out _)))
            {
                skippedCombos++;
                continue;
            }

            var names = combo.CardNames.Select(name => index.TryResolve(name, out var card) ? card!.Name : name).ToArray();
            combos.Add(new GoldfishCombo(names));
        }

        return (GoldfishCardProfiler.Profile(resolved, combos), warnings, skippedCombos);
    }

    private static bool IsBoard(DeckEntry entry, string board) =>
        string.Equals(entry.Board, board, StringComparison.OrdinalIgnoreCase);

    private static bool IsWin(string result) =>
        !result.Contains("self-mill", StringComparison.OrdinalIgnoreCase)
        && !result.TrimStart().StartsWith("you lose", StringComparison.OrdinalIgnoreCase)
        && WinningResults.Any(win => result.Contains(win, StringComparison.OrdinalIgnoreCase));
}
