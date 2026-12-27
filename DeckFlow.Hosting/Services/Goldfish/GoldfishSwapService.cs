using System.Globalization;
using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Knowledge.CardGrounding;
using DeckFlow.Core.Manabase;
using DeckFlow.Core.Models;
using DeckFlow.Core.Normalization;

namespace DeckFlow.Web.Services.Goldfish;

/// <summary>Resolves and profiles the current deck and each independent swap variant.</summary>
/// <param name="cardLoader">Shared deck and candidate card loader.</param>
/// <param name="spellbook">Complete combo lookup for all relevant cards.</param>
public sealed class GoldfishSwapService(GoldfishCardLoader cardLoader, ICompleteComboLookup spellbook)
    : IGoldfishSwapService
{
    /// <inheritdoc />
    public async Task<PreparedSwapTest> PrepareAsync(SwapRequest request, CancellationToken cancellationToken = default)
    {
        var candidates = request.Variants.SelectMany(variant => variant)
            .Select(swap => CandidateEntry(swap.In.Trim())).ToArray();
        var (entries, known, warnings, index, collectionCards) = await cardLoader
            .LoadAsync(request.DeckSource, request.Commander, tableDeck: false, cancellationToken, candidates)
            .ConfigureAwait(false);

        var lookupNames = collectionCards.Select(card => card.Name).Concat(entries.Select(entry => entry.Card.Name))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

        ScryfallCardData? Resolve(string name)
        {
            if (index.TryResolve(name, out var card))
            {
                return card;
            }

            // Use accent-insensitive aliases after exact and front-face matches.
            string normalized = CardNormalizer.Normalize(name);
            foreach (string lookupName in lookupNames)
            {
                if (CultureInfo.InvariantCulture.CompareInfo.Compare(normalized, CardNormalizer.Normalize(lookupName),
                        CompareOptions.IgnoreNonSpace) == 0
                    && index.TryResolve(lookupName, out card))
                {
                    return card;
                }
            }

            return null;
        }

        var orderedDeckNames = entries.Select(entry => entry.Card.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var deckNames = orderedDeckNames.ToHashSet(StringComparer.OrdinalIgnoreCase);

        string ResolveDeckName(string name)
        {
            if (index.TryResolve(name, out var card) && card is not null && deckNames.Contains(card.Name))
            {
                return card.Name;
            }

            var compare = CultureInfo.InvariantCulture.CompareInfo;
            string normalized = CardNormalizer.Normalize(name);
            foreach (string deckName in orderedDeckNames)
            {
                if (compare.Compare(normalized, CardNormalizer.Normalize(deckName), CompareOptions.IgnoreNonSpace) == 0)
                {
                    return deckName;
                }
            }

            string? suggestion = ClosestCardName.Find(name, orderedDeckNames);
            string message = $"'{name.Trim()}' is not in the deck.";
            throw new InvalidOperationException(suggestion is null ? message : $"{message} Did you mean '{suggestion}'?");
        }

        var keep = request.Keep.Select(ResolveDeckName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var commanderColors = entries.Where(entry => entry.IsCommander)
            .SelectMany(entry => entry.Card.ColorIdentity ?? []).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var incomingFallbacks = new Dictionary<string, ScryfallCardData?>(StringComparer.OrdinalIgnoreCase);
        var variantIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var variants = new List<(string Id, List<CardSwap> Swaps, IReadOnlyList<DeckCardEntry> Entries)>();
        foreach (var variant in request.Variants)
        {
            var removed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var added = new HashSet<string>(deckNames, StringComparer.OrdinalIgnoreCase);
            var replacements = new Dictionary<int, ScryfallCardData>();
            var swaps = new List<CardSwap>();
            foreach (var swap in variant)
            {
                string outName = ResolveDeckName(swap.Out);
                int position = entries.FindLastIndex(entry =>
                    string.Equals(entry.Card.Name, outName, StringComparison.OrdinalIgnoreCase));
                if (entries.Any(entry => entry.IsCommander &&
                    string.Equals(entry.Card.Name, outName, StringComparison.OrdinalIgnoreCase)))
                {
                    throw new InvalidOperationException($"Card '{outName}' is a commander.");
                }

                string inName = swap.In.Trim();
                var incoming = Resolve(inName);
                if (incoming is null && !incomingFallbacks.TryGetValue(inName, out incoming))
                {
                    incoming = await cardLoader.SearchFallbackCardAsync(inName, cancellationToken).ConfigureAwait(false);
                    incomingFallbacks.Add(inName, incoming);
                    if (incoming is not null)
                    {
                        index.Add(incoming);
                    }
                }

                if (incoming is null)
                {
                    throw new InvalidOperationException($"Could not resolve incoming card '{swap.In}'.");
                }

                swaps.Add(new CardSwap(outName, incoming.Name));
                if (string.Equals(outName, incoming.Name, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!removed.Add(outName))
                {
                    throw new InvalidOperationException($"Card '{outName}' is removed twice in one variant.");
                }

                if (keep.Contains(outName))
                {
                    throw new InvalidOperationException($"Card '{outName}' is on the keep list.");
                }

                if (!added.Add(incoming.Name) && !CardGroundingRules.IsBasicLandTypeLine(incoming.TypeLine))
                {
                    throw new InvalidOperationException($"Card '{incoming.Name}' is already in the deck.");
                }

                if (!CardGroundingRules.IsWithinColorIdentity(incoming.ColorIdentity, commanderColors))
                {
                    throw new InvalidOperationException($"Card '{incoming.Name}' is outside the commanders' color identity.");
                }

                replacements.Add(position, incoming);
            }

            string id = string.Join("; ", swaps.Select(swap => $"{swap.Out} > {swap.In}"));
            if (!variantIds.Add(id))
            {
                throw new InvalidOperationException($"The swap '{id}' is listed twice.");
            }

            variants.Add((id, swaps, ApplyReplacements(entries, replacements)));
        }

        var candidateNames = variants.SelectMany(variant => variant.Swaps).Select(swap => swap.In)
            .Distinct(StringComparer.OrdinalIgnoreCase);
        var comboEntries = known.Concat(candidateNames.Select(CandidateEntry)).ToArray();
        var comboResult = await spellbook.FindAllCombosAsync(comboEntries, cancellationToken).ConfigureAwait(false);
        if (comboResult is null)
        {
            throw new InvalidOperationException("Combo lookup was unavailable, so this swap could not be tested.");
        }

        var current = Build("Current", [], entries, comboResult, index);
        var prepared = variants.Select(variant => Build(
            variant.Id, variant.Swaps, variant.Entries, comboResult, index)).ToArray();
        return new PreparedSwapTest(current, prepared, warnings);
    }

    private static DeckEntry CandidateEntry(string name) =>
        new() { Name = name, NormalizedName = CardNormalizer.Normalize(name), Board = "mainboard", Quantity = 1 };

    private static IReadOnlyList<DeckCardEntry> ApplyReplacements(IReadOnlyList<DeckCardEntry> entries,
        IReadOnlyDictionary<int, ScryfallCardData> replacements)
    {
        if (replacements.Count == 0)
        {
            return entries;
        }

        var updated = new List<DeckCardEntry>();
        for (int i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            if (!replacements.TryGetValue(i, out var incoming))
            {
                updated.Add(entry);
                continue;
            }

            // Replacing the last copy keeps every other card in its original shuffle position.
            if (entry.Quantity > 1)
            {
                updated.Add(entry with { Quantity = entry.Quantity - 1 });
            }

            updated.Add(entry with { Card = incoming, Quantity = 1 });
        }

        return updated;
    }

    private static PreparedVariant Build(string id, IReadOnlyList<CardSwap> swaps, IReadOnlyList<DeckCardEntry> entries,
        CommanderSpellbookResult comboResult, ScryfallCardNameIndex index)
    {
        var deck = GoldfishCardProfiler.Profile(entries);
        var cards = deck.Commanders.Concat(deck.Library).ToArray();
        var (combos, skipped) = GoldfishComboBuilder.Build(comboResult, cards, index);
        var names = cards.Select(card => card.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var presentSkipped = skipped.Where(combo => combo.CardNames.All(names.Contains)).ToArray();
        return new PreparedVariant(id, swaps, entries,
            combos.Count == 0 ? deck : new GoldfishDeck(deck.Commanders, deck.Library, combos), presentSkipped);
    }
}
