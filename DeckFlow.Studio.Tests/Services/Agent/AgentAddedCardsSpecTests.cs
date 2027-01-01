using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.Services.Agent;
using DeckFlow.Studio.ViewModels.Agent;

namespace DeckFlow.Studio.Tests.Services.Agent;

public sealed class AgentAddedCardsSpecTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Apply_NoConsideringBoard_CreatesIt(bool hasBoards)
    {
        var first = Card("First");
        var second = Card("Second");
        var sideboard = Board(AgentCandidateBoardKind.Sideboard, Guid.NewGuid());
        var maybeboard = Board(AgentCandidateBoardKind.Maybeboard, Guid.NewGuid());
        var spec = Spec() with { CandidateBoards = hasBoards ? [sideboard, maybeboard] : null };

        var result = AgentAddedCardsSpec.Apply(spec, [first, second]);

        var boards = Assert.IsAssignableFrom<IReadOnlyList<AgentCandidateBoard>>(result.CandidateBoards);
        Assert.Equal(hasBoards ? 3 : 1, boards.Count);
        if (hasBoards)
        {
            Assert.Same(sideboard, boards[0]);
            Assert.Same(maybeboard, boards[1]);
        }

        Assert.Equal(AgentCandidateBoardKind.Considering, boards[^1].Kind);
        Assert.Equal<Guid>([first.CardId, second.CardId], boards[^1].CardIds);
        Assert.Equal(first.Name, result.CanonicalCards[first.CardId].Name);
        Assert.Equal(second.Name, result.CanonicalCards[second.CardId].Name);
        Assert.Empty(spec.CanonicalCards);
    }

    [Fact]
    public void Apply_ExistingConsideringBoard_AppendsAndKeepsOrder()
    {
        var existing = Card("Existing");
        var first = Card("First");
        var second = Card("Second");
        var sideboard = Board(AgentCandidateBoardKind.Sideboard, Guid.NewGuid());
        var considering = Board(AgentCandidateBoardKind.Considering, existing.CardId);
        var maybeboard = Board(AgentCandidateBoardKind.Maybeboard, Guid.NewGuid());
        var spec = Spec(existing) with { CandidateBoards = [sideboard, considering, maybeboard] };

        var result = AgentAddedCardsSpec.Apply(spec, [first, second]);

        Assert.Collection(result.CandidateBoards!,
            board => Assert.Same(sideboard, board),
            board =>
            {
                Assert.Equal(AgentCandidateBoardKind.Considering, board.Kind);
                Assert.Equal<Guid>([existing.CardId, first.CardId, second.CardId], board.CardIds);
            },
            board => Assert.Same(maybeboard, board));
        Assert.Same(considering, spec.CandidateBoards![1]);
        Assert.Equal(existing.CardId, Assert.Single(considering.CardIds));
    }

    [Fact]
    public void Apply_NoCards_ReturnsSameSpec()
    {
        var spec = Spec();

        Assert.Same(spec, AgentAddedCardsSpec.Apply(spec, []));
    }

    [Fact]
    public void Apply_ExistingCanonicalCard_KeepsCategories()
    {
        var card = Card("Owner input");
        var identity = new AgentWorkbenchCardIdentity { Name = "Canonical name", Categories = ["Ramp"] };
        var spec = Spec() with
        {
            CanonicalCards = new Dictionary<Guid, AgentWorkbenchCardIdentity> { [card.CardId] = identity }
        };

        var result = AgentAddedCardsSpec.Apply(spec, [card]);

        Assert.Same(identity, result.CanonicalCards[card.CardId]);
        Assert.Equal(card.CardId, Assert.Single(Assert.Single(result.CandidateBoards!).CardIds));
    }

    [Fact]
    public void Add_InitialDeckById_ReturnsInDeck()
    {
        var imported = Card("Imported");
        var spec = Spec(imported) with { InitialDeck = [new() { CardId = imported.CardId }] };
        var draft = new AgentRunDraftState();

        Assert.Equal(AgentCardAddResult.InDeck, AgentAddedCardsSpec.Add(spec, draft, imported with { Name = "Renamed" }));
        Assert.Empty(draft.ApprovedCards);
        Assert.Empty(draft.AddedCards);
    }

    [Fact]
    public void Add_CommanderOutsideInitialDeck_ReturnsInDeck()
    {
        var commander = Card("Commander");
        var spec = Spec(commander) with { Commanders = [new() { CardId = commander.CardId, Slot = 1 }] };
        var draft = new AgentRunDraftState();

        Assert.Equal(AgentCardAddResult.InDeck, AgentAddedCardsSpec.Add(spec, draft, commander));
        Assert.Empty(draft.ApprovedCards);
        Assert.Empty(draft.AddedCards);
    }

    [Fact]
    public void Add_MatchingBoardAndDeckCards_PrefersDeckAcrossMatchingIdentities()
    {
        var boardCard = Card("Lim-Dûl's Vault");
        var deckCard = Card("Lim-Dûl's Vault");
        var spec = Spec(boardCard, deckCard) with
        {
            InitialDeck = [new() { CardId = deckCard.CardId }],
            CandidateBoards = [Board(AgentCandidateBoardKind.Sideboard, boardCard.CardId)]
        };
        var draft = new AgentRunDraftState();

        var result = AgentAddedCardsSpec.Add(spec, draft, boardCard with { Name = "LIM-DUL'S VAULT" });

        Assert.Equal(AgentCardAddResult.InDeck, result);
        Assert.Empty(draft.ApprovedCards);
        Assert.Empty(draft.AddedCards);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Add_ImportedBoardCard_TicksImportedIdOnceEvenWhenFull(bool full)
    {
        var imported = Card("Lim-Dûl's Vault");
        var requested = Card("LIM-DUL'S VAULT");
        var boardIds = new[] { imported.CardId }.Concat(
            Enumerable.Range(0, full ? AgentCostTable.MaxCandidateBoardCards - 1 : 0)
                .Select(_ => Guid.NewGuid())).ToArray();
        var spec = Spec(imported) with { CandidateBoards = [Board(AgentCandidateBoardKind.Maybeboard, boardIds)] };
        var draft = new AgentRunDraftState();

        Assert.Equal(AgentCardAddResult.Ticked, AgentAddedCardsSpec.Add(spec, draft, requested));
        Assert.Equal(AgentCardAddResult.Ticked, AgentAddedCardsSpec.Add(spec, draft, requested));
        Assert.Equal(imported.CardId, Assert.Single(draft.ApprovedCards));
        Assert.Empty(draft.AddedCards);
    }

    [Theory]
    [InlineData(true, "Renamed")]
    [InlineData(false, "Lim-Dûl's Vault")]
    [InlineData(false, "LIM-DUL'S VAULT")]
    public void Add_AlreadyAddedByIdOrName_ReturnsAlreadyAdded(bool sameId, string name)
    {
        var existing = Card("Lim-Dûl's Vault");
        var requested = new AgentAddedCard(sameId ? existing.CardId : Guid.NewGuid(), name);
        var draft = new AgentRunDraftState();
        draft.AddedCards.Add(existing);

        Assert.Equal(AgentCardAddResult.AlreadyAdded, AgentAddedCardsSpec.Add(Spec(), draft, requested));
        Assert.Equal(existing, Assert.Single(draft.AddedCards));
        Assert.Empty(draft.ApprovedCards);
    }

    [Fact]
    public void Add_AtCapacityAcrossBoardsAndAddedCards_ReturnsFull()
    {
        var sharedId = Guid.NewGuid();
        var sideboardIds = new[] { sharedId }.Concat(
            Enumerable.Range(0, AgentCostTable.MaxCandidateBoardCards - 3).Select(_ => Guid.NewGuid())).ToArray();
        var spec = Spec() with
        {
            CandidateBoards =
            [
                Board(AgentCandidateBoardKind.Sideboard, sideboardIds),
                Board(AgentCandidateBoardKind.Maybeboard, sharedId)
            ]
        };
        var draft = new AgentRunDraftState();
        var existing = Card("Existing");
        draft.AddedCards.Add(existing);

        Assert.Equal(AgentCardAddResult.Full, AgentAddedCardsSpec.Add(spec, draft, Card("New")));
        Assert.Equal(existing, Assert.Single(draft.AddedCards));
        Assert.Empty(draft.ApprovedCards);
    }

    [Fact]
    public void Add_NewCard_AppendsInOrder()
    {
        var spec = Spec();
        var draft = new AgentRunDraftState();
        var first = Card("First");
        var second = Card("Second");

        Assert.Equal(AgentCardAddResult.Added, AgentAddedCardsSpec.Add(spec, draft, first));
        Assert.Equal(AgentCardAddResult.Added, AgentAddedCardsSpec.Add(spec, draft, second));
        Assert.Equal<AgentAddedCard>([first, second], draft.AddedCards);
        Assert.Empty(draft.ApprovedCards);
    }

    [Fact]
    public void ClearImport_ClearsAddedCardsAndColors()
    {
        var draft = new AgentRunDraftState { CommanderColors = ["G"] };
        draft.AddedCards.Add(Card("New"));

        draft.ClearImport();

        Assert.Empty(draft.AddedCards);
        Assert.Null(draft.CommanderColors);
    }

    private static AgentAddedCard Card(string name) => new(Guid.NewGuid(), name);

    private static AgentCandidateBoard Board(AgentCandidateBoardKind kind, params Guid[] cardIds) =>
        new() { Kind = kind, CardIds = cardIds };

    private static AgentWorkbenchRunSpec Spec(params AgentAddedCard[] cards) => new()
    {
        SchemaVersion = 1,
        Mode = AgentMode.Analyze,
        InitialDeck = [],
        Commanders = [],
        KnowledgeSource = AgentProvider.Local,
        CanonicalCards = cards.ToDictionary(card => card.CardId, card => new AgentWorkbenchCardIdentity
        {
            Name = card.Name
        })
    };
}
