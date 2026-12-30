using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Core.Loading;
using DeckFlow.Core.Manabase;
using DeckFlow.Core.Models;
using DeckFlow.Core.Normalization;
using DeckFlow.Core.Parsing;

namespace DeckFlow.Web.Services.Goldfish;

/// <summary>Loads and resolves cards for goldfish deck preparation.</summary>
/// <param name="loader">Deck source loader.</param>
/// <param name="resolver">Throttled Scryfall resolver.</param>
public sealed class GoldfishCardLoader(IDeckEntryLoader loader, IScryfallCardResolver resolver)
{
    private const int MaxDeckSourceChars = 100_000;

    /// <summary>Resolves deck entries and optional swap candidates and returns the card index and lookup warnings.</summary>
    internal async Task<(List<DeckCardEntry> Entries, List<(DeckEntry Entry, string OfficialName)> Known, List<string> Warnings,
        ScryfallCardNameIndex Index, IReadOnlyList<ScryfallCard> CollectionCards)> LoadAsync(
        string deckSource, string? commander, bool tableDeck, CancellationToken cancellationToken,
        IReadOnlyList<DeckEntry>? candidates = null, List<ScryfallCard>? deckFallbacks = null, bool exactCompleteNames = false,
        GoldfishCardRules? cardRules = null)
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

        IReadOnlyList<DeckEntry> collectionEntries = candidates is null ? entries : entries.Concat(candidates).ToArray();
        // Resolve local definitions in the same collection without adding them to the simulated deck.
        if (cardRules is { LocalCardNames.Count: > 0 })
        {
            // Pod callers don't request fallback metadata, but local validation still needs those cards.
            deckFallbacks ??= [];
            collectionEntries = collectionEntries.Concat(cardRules.LocalCardNames.Select(name => new DeckEntry
            {
                Name = name,
                NormalizedName = CardNormalizer.Normalize(name),
                Board = "mainboard",
                Quantity = 1,
            })).ToArray();
        }

        var cards = await ScryfallCollectionResolver.ResolveCardsAsync(collectionEntries, resolver.ExecuteCollectionAsync,
            "goldfish deck loading", cancellationToken).ConfigureAwait(false);
        var index = new ScryfallCardNameIndex();
        foreach (var card in cards)
        {
            index.Add(ScryfallCardDataMapper.ToCardData(card));
        }

        var missing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var resolved = new List<DeckCardEntry>();
        var known = new List<(DeckEntry Entry, string OfficialName)>();
        foreach (var entry in entries)
        {
            bool isCommander = IsBoard(entry, "commander");
            index.TryResolve(entry.Name, entry.SetCode, entry.CollectorNumber, out var card);
            if (exactCompleteNames && card is not null && !MatchesRequestedName(entry.Name, card.Name, allowProviderAlias: true))
            {
                card = null;
            }

            if (card is null && !missing.Contains(entry.Name))
            {
                var fallback = await SearchFallbackCardAsync(entry.Name, cancellationToken).ConfigureAwait(false);
                if (fallback is not null
                    && (!exactCompleteNames || MatchesRequestedName(entry.Name, fallback.Name, allowProviderAlias: true)))
                {
                    card = ScryfallCardDataMapper.ToCardData(fallback);
                    index.Add(card);
                    deckFallbacks?.Add(fallback);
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
                known.Add((entry, card.Name));
            }

            resolved.Add(new DeckCardEntry
            {
                Card = card,
                IsCommander = isCommander,
                Quantity = entry.Quantity,
            });
        }

        if (cardRules is { LocalCardNames.Count: > 0 } && deckFallbacks is not null)
        {
            cardRules.Validate(cards.Concat(deckFallbacks).Select(card => new DeckCardEntry
            {
                Card = ScryfallCardDataMapper.ToCardData(card),
                Quantity = 1,
                IsCommander = false,
            }));
        }

        return (resolved, known, warnings, index, cards);
    }

    /// <summary>Asks the configured resolver for a fallback when the collection lookup misses a name.</summary>
    internal Task<ScryfallCard?> SearchFallbackCardAsync(string name, CancellationToken cancellationToken) =>
        resolver.SearchFallbackCardAsync(name, cancellationToken);

    /// <summary>Matches complete names face by face and optionally accepts aliases for single-face requests.</summary>
    internal static bool MatchesRequestedName(string requestedName, string candidateName, bool allowProviderAlias = false)
    {
        if (!requestedName.Contains("//", StringComparison.Ordinal) && !requestedName.Contains(" / ", StringComparison.Ordinal))
        {
            // Scryfall can return the official card for an alternate printing name.
            return allowProviderAlias || CardNormalizer.EqualsIgnoringAccents(requestedName, candidateName);
        }

        // CardNormalizer compares front faces, so compare each face separately for a complete name.
        var requestedFaces = SplitFaces(requestedName);
        var candidateFaces = SplitFaces(candidateName);
        return requestedFaces.Length == candidateFaces.Length
            && requestedFaces.Zip(candidateFaces, CardNormalizer.EqualsIgnoringAccents).All(matches => matches);
    }

    /// <summary>Splits both supported double-faced card name separators and trims each face.</summary>
    private static string[] SplitFaces(string name) =>
        name.Replace(" / ", "//", StringComparison.Ordinal).Split("//", StringSplitOptions.TrimEntries);

    /// <summary>Checks the deck section without treating differences in capitalization as different boards.</summary>
    private static bool IsBoard(DeckEntry entry, string board) =>
        string.Equals(entry.Board, board, StringComparison.OrdinalIgnoreCase);
}
