using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Core.Normalization;
using DeckFlow.Studio.ViewModels.Agent;

namespace DeckFlow.Studio.Services.Agent;

internal static class AgentAddedCardsSpec
{
    internal static AgentWorkbenchRunSpec Apply(AgentWorkbenchRunSpec spec, IReadOnlyList<AgentAddedCard> added)
    {
        if (added.Count == 0)
        {
            return spec;
        }

        var canonicalCards = new Dictionary<Guid, AgentWorkbenchCardIdentity>(spec.CanonicalCards);
        foreach (var card in added)
        {
            canonicalCards.TryAdd(card.CardId, new AgentWorkbenchCardIdentity { Name = card.Name });
        }

        var boards = spec.CandidateBoards?.ToList() ?? [];
        var addedIds = added.Select(card => card.CardId);
        var consideringIndex = boards.FindIndex(board => board.Kind == AgentCandidateBoardKind.Considering);
        if (consideringIndex >= 0)
        {
            var considering = boards[consideringIndex];
            boards[consideringIndex] = considering with { CardIds = [.. considering.CardIds, .. addedIds] };
        }
        else
        {
            boards.Add(new AgentCandidateBoard { Kind = AgentCandidateBoardKind.Considering, CardIds = addedIds.ToArray() });
        }

        return spec with { CanonicalCards = canonicalCards, CandidateBoards = boards };
    }

    internal static bool IsInDeck(
        AgentWorkbenchRunSpec spec, Guid cardId, string name) =>
        spec.InitialDeck.Any(entry => MatchesCanonical(spec, entry.CardId, cardId, name))
        || spec.Commanders.Any(commander => MatchesCanonical(spec, commander.CardId, cardId, name));

    internal static bool IsAlreadyAdded(
        AgentRunDraftState draft, Guid cardId, string name) =>
        draft.AddedCards.Any(added => added.CardId == cardId
            || CardNormalizer.EqualsIgnoringAccents(added.Name, name));

    private static bool MatchesCanonical(
        AgentWorkbenchRunSpec spec, Guid id, Guid cardId, string name) =>
        id == cardId
        || (spec.CanonicalCards.TryGetValue(id, out var identity)
            && CardNormalizer.EqualsIgnoringAccents(identity.Name, name));

    internal static AgentCardAddResult Add(AgentWorkbenchRunSpec spec, AgentRunDraftState draft, AgentAddedCard card)
    {
        if (IsInDeck(spec, card.CardId, card.Name))
        {
            return AgentCardAddResult.InDeck;
        }

        var boards = spec.CandidateBoards ?? [];
        foreach (var id in boards.SelectMany(board => board.CardIds))
        {
            if (MatchesCanonical(spec, id, card.CardId, card.Name))
            {
                draft.ApprovedCards.Add(id);
                return AgentCardAddResult.Ticked;
            }
        }

        if (IsAlreadyAdded(draft, card.CardId, card.Name))
        {
            return AgentCardAddResult.AlreadyAdded;
        }

        if (boards.Sum(board => board.CardIds.Count) + draft.AddedCards.Count >= AgentCostTable.MaxCandidateBoardCards)
        {
            return AgentCardAddResult.Full;
        }

        draft.AddedCards.Add(card);
        return AgentCardAddResult.Added;
    }
}
