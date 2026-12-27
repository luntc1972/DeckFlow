using System.Net;
using DeckFlow.CLI;
using DeckFlow.Core.Models;
using DeckFlow.Core.CutLab;
using DeckFlow.Core.Integration;
using DeckFlow.Web.Services.CutLab;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Web.Services.Scryfall;
using RestSharp;
using Xunit;
using static DeckFlow.CLI.Tests.RoleFloorBulkFile;

namespace DeckFlow.CLI.Tests;

public sealed class RoleFloorDeckCounterTests
{
    private const string Maker = "Rosie Cotton";
    private const string MakerText = "When Rosie Cotton enters, create a Food token.";
    private const string Enabler = "The Cabbage Merchant";
    private const string EnablerText = "Tap two untapped Foods you control: Add one mana of any color.";
    private const string Draw = CutLabRoleKeys.Draw;
    private const string Ramp = CutLabRoleKeys.Ramp;
    private const string Wincons = CutLabRoleKeys.Wincons;

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    public async Task CountRoles_CountsBothCommandersWhenPresent(bool hasPartner, int expected)
    {
        var counter = await CounterWithoutMatchingCombosAsync(new Dictionary<string, IReadOnlyList<string>>
        {
            ["Commander"] = [Draw],
            ["Partner"] = [Draw]
        });

        Assert.Equal(expected, counter.CountRoles([], hasPartner ? ["Commander", "Partner"] : ["Commander"])[Draw]);
    }

    [Fact]
    public async Task CountRoles_CountsCardOnBothBoardsOnlyOnce()
    {
        var counter = await CounterWithoutMatchingCombosAsync(new Dictionary<string, IReadOnlyList<string>> { ["Commander"] = [Draw] });

        Assert.Equal(1, counter.CountRoles(["Commander"], ["Commander"])[Draw]);
    }

    [Theory]
    [InlineData(false, false, 0)]
    [InlineData(true, false, 1)]
    [InlineData(false, true, 1)]
    public async Task CountRoles_TokenMakerNeedsEnablerOnEitherBoard(bool mainboardEnabler, bool commanderEnabler, int expected)
    {
        var counter = await CounterWithoutMatchingCombosAsync();
        var counts = counter.CountRoles(
            mainboardEnabler ? [Maker, Enabler] : [Maker],
            commanderEnabler ? [Enabler] : []);

        Assert.Equal(expected, counts[Ramp]);
    }

    [Fact]
    public async Task CountRoles_CountsEachWinningComboPieceOnceAcrossCombos()
    {
        using var bulkFile = new RoleFloorBulkFile();
        var index = await bulkFile.LoadAsync([
            Variant("1", [Use("A"), Use("B")]),
            Variant("2", [Use("A"), Use("C")])
        ]);

        Assert.Equal(3, Counter(index).CountRoles(["A", "B", "C"], [])[Wincons]);
    }

    [Theory]
    [InlineData("Infinite colorless mana", true)]
    [InlineData("Infinite damage", false)]
    public async Task CountRoles_ManaOnlyAndIncompleteCombosDoNotCount(string result, bool complete)
    {
        using var bulkFile = new RoleFloorBulkFile();
        var index = await bulkFile.LoadAsync([Variant("1", [Use("A"), Use("B")], result)]);

        Assert.Equal(0, Counter(index).CountRoles(complete ? ["A", "B"] : ["A"], [])[Wincons]);
    }

    [Fact]
    public async Task CountRoles_GrantsWinconsToCommanderComboPiece()
    {
        using var bulkFile = new RoleFloorBulkFile();
        var index = await bulkFile.LoadAsync([Variant("1", [Use("Commander", mustBeCommander: true), Use("B")])]);

        Assert.Equal(2, Counter(index).CountRoles(["B"], ["Commander"])[Wincons]);
    }

    [Fact]
    public async Task CountRoles_SkipsCardsWithNoKnownRoles()
    {
        var counter = await CounterWithoutMatchingCombosAsync();
        Assert.All(counter.CountRoles(["Unknown"], []).Values, count => Assert.Equal(0, count));
    }

    [Fact]
    public async Task CountRoles_MatchesCutLabForCommanderTokenRampAndWinningCombo()
    {
        const string commander = "Commander";
        const string piece = "Combo Piece";
        const string creature = "Legendary Creature";
        ScryfallCard[] cards =
        [
            Card(commander, "At the beginning of your upkeep, draw a card."),
            Card(Maker, MakerText),
            Card(Enabler, EnablerText),
            Card(piece, null)
        ];
        string[] commanders = [commander];
        string[] mainboard = [Maker, Enabler, piece];
        string[] targetRoles =
        [
            "lands", Ramp, Draw, "interaction-targeted", "interaction-mass",
            "protection", "engines", "payoffs", Wincons, "tutor"
        ];
        var pool = cards.Select(card => new CutLabPoolCard
        {
            Name = card.Name,
            TypeLine = card.TypeLine,
            Quantity = 1,
            IsCommander = card.Name == commander
        }).ToArray();
        var resolver = new LocalCardResolver(cards);
        var builder = new CutLabAnalysisContextBuilder(resolver, new CutLabResolvedCardCache(),
            new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()),
            new LocalSpellbookService(new SpellbookCombo([commander, piece], ["Win the game"], "")));
        var context = await builder.BuildAsync(pool, "Focused", commanders);

        Assert.Contains(Draw, context.RolesByCardName[commander]);
        Assert.Contains(Ramp, context.RolesByCardName[Maker]);
        Assert.Contains(Wincons, context.RolesByCardName[commander]);
        Assert.Contains(Wincons, context.RolesByCardName[piece]);

        var noTags = new Dictionary<string, IReadOnlyList<string>>();
        var baseRoles = context.ResolvedCards.ToDictionary(card => card.Name,
            card => RoleFloorCardClassifier.Classify(card.Name, card, noTags, context.Mode));
        var oracleText = cards.ToDictionary(card => card.Name, card => card.OracleText ?? string.Empty);
        using var bulkFile = new RoleFloorBulkFile();
        var index = await bulkFile.LoadAsync([Variant("1", [Use(commander), Use(piece)], "Win the game")]);
        var actual = new RoleFloorDeckCounter(baseRoles, oracleText, index, targetRoles).CountRoles(mainboard, commanders);

        var expected = targetRoles.Select(role => context.RoleCounts.GetValueOrDefault(role));
        Assert.Equal(expected, targetRoles.Select(role => actual[role]));

        static ScryfallCard Card(string name, string? text)
            => new(name, null, creature, text, null, null, null, null, null, null, null);
    }

    private sealed class LocalCardResolver(IReadOnlyList<ScryfallCard> cards) : IScryfallCardResolver
    {
        public Task<RestResponse<ScryfallCollectionResponse>> ExecuteCollectionAsync(
            RestRequest request, CancellationToken cancellationToken, Action? onRequestAdmitted)
            => Task.FromResult(new RestResponse<ScryfallCollectionResponse>(request)
            {
                StatusCode = HttpStatusCode.OK,
                Data = new ScryfallCollectionResponse(cards.ToList(), [])
            });

        public Task<ScryfallCard?> SearchFallbackCardAsync(string cardName, CancellationToken cancellationToken)
            => ResolveSingleAsync(cardName, cancellationToken);

        public Task<ScryfallCard?> SearchPrintingFallbackCardAsync(string cardName, CancellationToken cancellationToken)
            => ResolveSingleAsync(cardName, cancellationToken);

        public Task<ScryfallCard?> ResolveSingleAsync(string cardName, CancellationToken cancellationToken)
            => Task.FromResult(cards.FirstOrDefault(card => string.Equals(card.Name, cardName, StringComparison.OrdinalIgnoreCase)));
    }

    private sealed class LocalSpellbookService(SpellbookCombo combo) : ICommanderSpellbookService
    {
        public Task<CommanderSpellbookResult?> FindCombosAsync(
            IReadOnlyList<DeckEntry> entries, CancellationToken cancellationToken = default)
            => Task.FromResult<CommanderSpellbookResult?>(new CommanderSpellbookResult([combo], []));
    }

    private static async Task<RoleFloorDeckCounter> CounterWithoutMatchingCombosAsync(
        IReadOnlyDictionary<string, IReadOnlyList<string>>? roles = null)
    {
        using var bulkFile = new RoleFloorBulkFile();
        var index = await bulkFile.LoadAsync([Variant("unrelated", [Use("Unrelated A"), Use("Unrelated B")])]);
        return Counter(index, roles);
    }

    private static RoleFloorDeckCounter Counter(
        RoleFloorComboIndex index,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? roles = null)
        => new(roles ?? new Dictionary<string, IReadOnlyList<string>>(),
            new Dictionary<string, string> { [Maker] = MakerText, [Enabler] = EnablerText },
            index, [Draw, Ramp, Wincons]);
}
