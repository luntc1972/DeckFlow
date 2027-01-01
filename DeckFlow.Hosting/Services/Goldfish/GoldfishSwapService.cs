using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Integration.Scryfall;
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
        var deckFallbacks = new List<ScryfallCard>();
        var (entries, known, warnings, index, collectionCards) = await cardLoader
            .LoadAsync(request.DeckSource, request.Commander, tableDeck: false, cancellationToken, candidates, deckFallbacks,
                exactCompleteNames: true)
            .ConfigureAwait(false);

        var legalities = new Dictionary<string, IReadOnlyDictionary<string, string>?>(StringComparer.OrdinalIgnoreCase);
        foreach (var card in collectionCards.Concat(deckFallbacks))
        {
            legalities.TryAdd(card.Name, card.Legalities);
        }

        var lookupNames = collectionCards.Select(card => card.Name).Concat(entries.Select(entry => entry.Card.Name))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

        // Resolves the requested card or deck input for the swap comparison.
        ScryfallCardData? Resolve(string name)
        {
            if (index.TryResolve(name, out var card) && card is not null
                && GoldfishCardLoader.MatchesRequestedName(name, card.Name))
            {
                return card;
            }

            // Use accent-insensitive aliases after exact and front-face matches.
            foreach (string lookupName in lookupNames)
            {
                if (GoldfishCardLoader.MatchesRequestedName(name, lookupName)
                    && index.TryResolve(lookupName, out card) && card is not null
                    && GoldfishCardLoader.MatchesRequestedName(name, card.Name))
                {
                    return card;
                }
            }

            return null;
        }

        var orderedDeckNames = entries.Select(entry => entry.Card.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var deckNames = orderedDeckNames.ToHashSet(StringComparer.OrdinalIgnoreCase);

        // Determines which deck name to display for the comparison.
        string ResolveDeckName(string name)
        {
            if (index.TryResolve(name, out var card) && card is not null && deckNames.Contains(card.Name)
                && GoldfishCardLoader.MatchesRequestedName(name, card.Name))
            {
                return card.Name;
            }

            foreach (string deckName in orderedDeckNames)
            {
                if (GoldfishCardLoader.MatchesRequestedName(name, deckName))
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
        var illegalIncoming = new List<string>();
        var unknownLegalityIncoming = new List<string>();
        var incomingFallbacks = new Dictionary<string, ScryfallCardData?>(StringComparer.OrdinalIgnoreCase);
        var variantIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var positionsByName = Enumerable.Range(0, entries.Count)
            .ToLookup(position => entries[position].Card.Name, StringComparer.OrdinalIgnoreCase);
        var variants = new List<(string Id, List<CardSwap> Swaps, IReadOnlyList<DeckCardEntry> Entries)>();
        foreach (var variant in request.Variants)
        {
            var added = new HashSet<string>(deckNames, StringComparer.OrdinalIgnoreCase);
            var replacements = new Dictionary<int, List<ScryfallCardData>>();
            var swaps = new List<CardSwap>();
            foreach (var swap in variant)
            {
                string outName = ResolveDeckName(swap.Out);
                if (entries.Any(entry => entry.IsCommander &&
                    string.Equals(entry.Card.Name, outName, StringComparison.OrdinalIgnoreCase)))
                {
                    throw new InvalidOperationException($"Card '{outName}' is a commander.");
                }

                string inName = swap.In.Trim();
                var incoming = Resolve(inName);
                if (incoming is null && !incomingFallbacks.TryGetValue(inName, out incoming))
                {
                    var fallback = await cardLoader.SearchFallbackCardAsync(inName, cancellationToken).ConfigureAwait(false);
                    if (fallback is not null && GoldfishCardLoader.MatchesRequestedName(inName, fallback.Name, allowProviderAlias: true))
                    {
                        incoming = ScryfallCardDataMapper.ToCardData(fallback);
                        index.Add(incoming);
                        legalities.TryAdd(incoming.Name, fallback.Legalities);
                    }

                    incomingFallbacks.Add(inName, incoming);
                }

                if (incoming is null)
                {
                    throw new InvalidOperationException($"Could not resolve incoming card '{swap.In}'.");
                }

                var legality = CardGroundingRules.GetCommanderLegality(incoming.Name, legalities.GetValueOrDefault(incoming.Name));
                if (legality == false)
                {
                    illegalIncoming.Add(incoming.Name);
                }
                else if (legality is null)
                {
                    unknownLegalityIncoming.Add(incoming.Name);
                }

                swaps.Add(new CardSwap(outName, incoming.Name));
                if (string.Equals(outName, incoming.Name, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var positions = positionsByName[outName];
                int position = positions.Reverse().FirstOrDefault(entryIndex =>
                    (replacements.GetValueOrDefault(entryIndex)?.Count ?? 0) < entries[entryIndex].Quantity, -1);
                int priorCuts = positions.Sum(entryIndex => replacements.GetValueOrDefault(entryIndex)?.Count ?? 0);
                if (position < 0 || (priorCuts > 0 && !CardGroundingRules.IsBasicLandTypeLine(entries[position].Card.TypeLine)))
                {
                    string count = priorCuts == 1 ? "twice" : $"{priorCuts + 1} times";
                    throw new InvalidOperationException($"Card '{outName}' is removed {count} in one variant.");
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

                if (!replacements.TryGetValue(position, out var copies))
                {
                    copies = [];
                    replacements.Add(position, copies);
                }

                copies.Add(incoming);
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
        var comboEntries = known
            .Select(card => card.Entry with
            {
                Name = card.OfficialName,
                NormalizedName = CardNormalizer.Normalize(card.OfficialName),
            })
            .Concat(candidateNames.Select(CandidateEntry)).ToArray();
        var comboResult = await spellbook.FindAllCombosAsync(comboEntries, cancellationToken).ConfigureAwait(false);
        if (comboResult is null)
        {
            throw new InvalidOperationException("Combo lookup was unavailable, so this swap could not be tested.");
        }

        var current = Build("Current", [], entries, comboResult, index);
        var prepared = variants.Select(variant => ReferenceEquals(entries, variant.Entries)
            ? current with { Id = variant.Id, Swaps = variant.Swaps }
            : Build(variant.Id, variant.Swaps, variant.Entries, comboResult, index)).ToArray();
        return new PreparedSwapTest(current, prepared, warnings)
        {
            IllegalIncoming = illegalIncoming.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
            UnknownLegalityIncoming = unknownLegalityIncoming.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
        };
    }

    /// <summary>Associates a replacement candidate with its deck information.</summary>
    private static DeckEntry CandidateEntry(string name) =>
        new() { Name = name, NormalizedName = CardNormalizer.Normalize(name), Board = "mainboard", Quantity = 1 };

    /// <summary>Applies the requested substitutions to the original list.</summary>
    private static IReadOnlyList<DeckCardEntry> ApplyReplacements(IReadOnlyList<DeckCardEntry> entries,
        IReadOnlyDictionary<int, List<ScryfallCardData>> replacements)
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

            // Cuts consume copies from the end, so write replacements in reverse cut order.
            if (entry.Quantity > incoming.Count)
            {
                updated.Add(entry with { Quantity = entry.Quantity - incoming.Count });
            }

            for (int copy = incoming.Count - 1; copy >= 0; copy--)
            {
                updated.Add(entry with { Card = incoming[copy], Quantity = 1 });
            }
        }

        return updated;
    }

    /// <summary>Builds the simulation data needed to evaluate a candidate.</summary>
    private static PreparedVariant Build(string id, IReadOnlyList<CardSwap> swaps, IReadOnlyList<DeckCardEntry> entries,
        CommanderSpellbookResult comboResult, ScryfallCardNameIndex index)
    {
        var deck = GoldfishCardProfiler.Profile(entries);
        var cards = deck.Commanders.Concat(deck.Library).ToArray();
        var (combos, skipped) = GoldfishComboBuilder.Build(comboResult, cards, index, table: false);
        var names = cards.Select(card => card.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var presentSkipped = skipped.Where(combo => combo.CardNames.All(names.Contains)).ToArray();
        return new PreparedVariant(id, swaps, entries,
            combos.Count == 0 ? deck : new GoldfishDeck(deck.Commanders, deck.Library, combos), presentSkipped);
    }
}
