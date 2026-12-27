using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Manabase;

namespace DeckFlow.CLI;

/// <summary>Loads commander deck membership and counts roles for representative decks.</summary>
internal sealed class RoleFloorCommanderDecks
{
    private readonly RoleFloorDeckCounter _counter;

    internal RoleFloorCommanderDecks(
        IReadOnlyDictionary<string, ScryfallCardData> resolvedCards,
        IReadOnlyDictionary<string, IReadOnlyList<string>> categoriesByName,
        ManabaseMode mode,
        RoleFloorComboIndex comboIndex,
        IReadOnlyList<string> targetRoles)
    {
        // Each card name counts once per Postgres deck. EDHREC quantities are applied in its tally.
        RolesByName = resolvedCards.ToDictionary(
            pair => pair.Key,
            pair => RoleFloorCardClassifier.Classify(pair.Key, pair.Value, categoriesByName, mode),
            StringComparer.OrdinalIgnoreCase);

        var frontOracleTextByName = resolvedCards.ToDictionary(
            pair => pair.Key,
            pair => ScryfallCardFactMapper.ToCardFact(pair.Value, quantity: 1).FrontOracleText,
            StringComparer.OrdinalIgnoreCase);
        _counter = new RoleFloorDeckCounter(RolesByName, frontOracleTextByName, comboIndex, targetRoles);
    }

    internal IReadOnlyDictionary<string, IReadOnlyList<string>> RolesByName { get; }

    internal static async Task<Dictionary<long, RoleFloorDeckMembership>> LoadAsync(
        CategoryKnowledgeRepository repository,
        string commanderName,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<CommanderDeckCard> deckCards =
            await repository.GetDeckCardsForCommanderAsync(
                commanderName,
                boards: ["mainboard", "commander"],
                cancellationToken: cancellationToken).ConfigureAwait(false);

        return deckCards
            .GroupBy(deckCard => deckCard.DeckId)
            .Where(group => group.Any(deckCard => deckCard.Board == "mainboard"))
            .ToDictionary(
                group => group.Key,
                group => new RoleFloorDeckMembership(
                    group.Where(card => card.Board == "mainboard").Select(card => card.CardName).ToArray(),
                    group.Where(card => card.Board == "commander").Select(card => card.CardName).ToArray()));
    }

    internal static Dictionary<long, RoleFloorDeckMembership> DeduplicateDecks(
        IReadOnlyDictionary<long, RoleFloorDeckMembership> rawDecks,
        IReadOnlyDictionary<long, string?> contentHashes)
    {
        var representatives = new Dictionary<long, RoleFloorDeckMembership>();

        foreach (IGrouping<string?, long> hashGroup in rawDecks.Keys.GroupBy(
                     deckId => contentHashes.TryGetValue(deckId, out string? hash) ? hash : null,
                     StringComparer.Ordinal))
        {
            if (hashGroup.Key is null)
            {
                foreach (long deckId in hashGroup)
                {
                    representatives[deckId] = rawDecks[deckId];
                }

                continue;
            }

            long representativeDeckId = hashGroup.Min();
            representatives[representativeDeckId] = rawDecks[representativeDeckId];
        }

        return representatives;
    }

    internal void CountRepresentativeDecks(
        IReadOnlyDictionary<long, RoleFloorDeckMembership> representativeDecks,
        Dictionary<long, IReadOnlyDictionary<string, int>> roleCounts)
    {
        foreach ((long deckId, RoleFloorDeckMembership deck) in representativeDecks)
        {
            roleCounts[deckId] = _counter.CountRoles(deck.Mainboard, deck.Commanders);
        }
    }
}
