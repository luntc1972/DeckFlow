using DeckFlow.Core.CutLab;
using DeckFlow.Core.Goldfish.Swaps;
using DeckFlow.Core.Manabase;
using DeckFlow.Web.Services.Goldfish;
using Xunit;

namespace DeckFlow.Web.Tests.Services.Goldfish;

/// <summary>Verifies interaction odds, floor counts, and manual card-role corrections.</summary>
public sealed class SwapInteractionServiceTests
{
    private const string SwordsOracle = "Exile target creature. Its controller gains life equal to its power.";

    /// <summary>Compares the reported interaction odds with the expected opening-hand calculation.</summary>
    [Theory]
    [InlineData(11, 0.714, 0.810)]
    [InlineData(10, 0.678, 0.777)]
    public void OddsMatchHandCalculation(int hits, double by10, double by13)
    {
        var floors = new FloorResolver();
        var summary = new SwapInteractionService(floors).Summarize(
        [
            Entry("Swords to Plowshares", "Instant", SwordsOracle, 1, hits),
            Entry("Plains", "Basic Land — Plains", "({T}: Add {W}.)", 0, 98 - hits),
            Entry("Barrin, Tolarian Archmage", "Legendary Creature — Human Wizard",
                "When Barrin, Tolarian Archmage enters the battlefield, return up to one other target creature or planeswalker to its owner's hand.\nAt the beginning of your end step, if a permanent was put into your hand from the battlefield this turn, draw a card.",
                3, commander: true),
            Entry("Rograkh, Son of Rohgahh", "Legendary Creature — Kobold Warrior",
                "First strike, menace, trample\nPartner (You can have two commanders if both have partner.)", 0, commander: true)
        ], 3);

        Assert.Equal(by10, summary.SeenBy10, 3);
        Assert.Equal(by13, summary.SeenBy13, 3);
        Assert.Equal(hits + 1, summary.Counts[InteractionJob.RemoveOne]);
        Assert.Contains(summary.Cards, card => card.Name == "Barrin, Tolarian Archmage");
        Assert.Equal(hits + 1, summary.Answers[InteractionTarget.Creature]);
        Assert.Equal(8, summary.Floors["interaction-targeted"]);
        Assert.Equal(3, floors.State!.Intent.Bracket);
        Assert.Equal("Barrin, Tolarian Archmage", floors.State.Commander);
        Assert.Equal(new[] { "Barrin, Tolarian Archmage", "Rograkh, Son of Rohgahh" }, floors.CommanderNames);
        Assert.Equal(3d, floors.CommanderManaValue);
    }

    /// <summary>Checks that an explicit owner correction takes precedence over automatic classification.</summary>
    [Fact]
    public void OwnerCorrectionWins()
    {
        var summary = new SwapInteractionService(new FloorResolver()).Summarize(
            [Entry("Swords to Plowshares", "Instant", SwordsOracle, 1)], 3,
            new Dictionary<string, (InteractionJob, InteractionTarget)>
            {
                ["swords to plowshares"] = (InteractionJob.ProtectOwn, InteractionTarget.Artifact)
            });

        var card = Assert.Single(summary.Cards);
        Assert.True(card.FromOwner);
        Assert.Equal(InteractionJob.ProtectOwn, card.Jobs);
        Assert.Equal(InteractionTarget.Artifact, card.Hits);
        Assert.Equal(0d, summary.SeenBy10);
    }

    /// <summary>Checks that one card can cover several jobs without being counted twice against a floor.</summary>
    [Fact]
    public void CardWithTwoJobsCountsOncePerFloor()
    {
        var summary = new SwapInteractionService(new FloorResolver()).Summarize(
            [Entry("Mystic Confluence", "Instant",
                "Choose three. You may choose the same mode more than once.\n• Counter target spell unless its controller pays {3}.\n• Return target creature to its owner's hand.\n• Draw a card.", 5, 2)], 3);

        Assert.Equal(2, summary.Counts[InteractionJob.StopSpell]);
        Assert.Equal(2, summary.Counts[InteractionJob.RemoveOne]);
        Assert.Equal(2, summary.CountTowardFloor("interaction-targeted"));
    }

    /// <summary>Checks that graveyard-only removal is not treated as ordinary table removal for floor coverage.</summary>
    [Fact]
    public void GraveyardOnlyRemovalRoleIsUnclear()
    {
        var summary = new SwapInteractionService(new FloorResolver()).Summarize(
            [Entry("Rest in Peace", "Enchantment",
                 "When this enchantment enters, exile all graveyards.\nIf a card or token would be put into a graveyard from anywhere, exile it instead.", 2)], 3);

        Assert.Empty(summary.Cards);
        Assert.Equal(new[] { "Rest in Peace" }, summary.Unclear);
    }

    /// <summary>Builds a deck entry with printed Oracle text and a fixture card quantity.</summary>
    private static DeckCardEntry Entry(string name, string type, string oracle, double manaValue, int quantity = 1,
        bool commander = false) =>
        new()
        {
            Card = new() { Name = name, TypeLine = type, OracleText = oracle, Cmc = manaValue },
            Quantity = quantity,
            IsCommander = commander
        };

    /// <summary>Supplies the deterministic interaction floors used by service tests.</summary>
    private sealed class FloorResolver : ICutLabFloorResolver
    {
        public CutLabState? State { get; private set; }

        public double CommanderManaValue { get; private set; }

        public IReadOnlyList<string> CommanderNames { get; private set; } = [];

        /// <summary>Returns the configured interaction floors for the request.</summary>
        public IReadOnlyList<CutLabResolvedFloor> Resolve(CutLabState state, double commanderManaValue,
            IReadOnlyList<string> commanderNames)
        {
            State = state;
            CommanderManaValue = commanderManaValue;
            CommanderNames = commanderNames;
            return
            [
                new() { Role = "interaction-targeted", Floor = 8 },
                new() { Role = "interaction-mass", Floor = 2 },
                new() { Role = "protection", Floor = 2 },
                new() { Role = "ramp", Floor = 9 }
            ];
        }
    }
}
