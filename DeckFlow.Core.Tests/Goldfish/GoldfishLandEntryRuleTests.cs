using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishLandEntryRuleTests
{
    private static readonly GoldfishCard TestLand = Land with { Name = "Local Coast", IsBasicLand = false, LandTypes = ManaColor.None };

    [Fact]
    public void LandEntersTapped_LocalTypedLand_UsesDeckRuleAndMatchesEitherType()
    {
        var rules = LocalRules("""
            { "card":"Local Coast", "note":"Check land.", "landEntry":{
                "condition":"minimumTypedLands", "count":1, "types":["Plains","Island"] } }
            """);
        var player = Player(rules, Land with { Name = "Island", LandTypes = ManaColor.Blue }, TestLand);
        Assert.True(player.LandEntersTapped(TestLand));
        PlaceLand(player, 1);
        Assert.False(player.LandEntersTapped(TestLand));
    }

    [Theory]
    [InlineData("Dreamroot Cascade", 2, true)]
    [InlineData("Seachrome Coast", 3, false)]
    [InlineData("Canopy Vista", 2, true)]
    [InlineData("Mystic Sanctuary", 3, true)]
    public void LandEntersTapped_ShippedThreshold_CountsQualifyingLandsOnly(string name, int threshold, bool before)
    {
        var candidate = TestLand with { Name = name };
        var island = Land with { Name = "Island", LandTypes = ManaColor.Blue };
        var player = Player(GoldfishCardRules.Default, island, island, island, TestLand, candidate);
        if (name is "Canopy Vista" or "Mystic Sanctuary")
        {
            PlaceLand(player, 4);
        }
        for (int i = 1; i < threshold; i++)
        {
            PlaceLand(player, i);
        }
        Assert.Equal(before, player.LandEntersTapped(candidate));
        PlaceLand(player, threshold);
        Assert.Equal(!before, player.LandEntersTapped(candidate));
    }

    [Fact]
    public void LandEntersTapped_ShippedRevealLand_RequiresMatchingLandInHand()
    {
        var port = TestLand with { Name = "Port Town" };
        var player = Player(GoldfishCardRules.Default, Land, port, TestLand);
        Assert.False(player.LandEntersTapped(port));
        PlaceLand(player, 1);
        Assert.True(player.LandEntersTapped(port));
    }

    [Fact]
    public void LandEntersTapped_ShippedLegendaryCondition_RequiresCreature()
    {
        var shire = TestLand with { Name = "The Shire" };
        var hero = Blank with { Name = "Hero", IsCreature = true, IsLegendary = true, IsPermanent = true, Types = CardType.Creature };
        var player = Player(GoldfishCardRules.Default, Land with { IsLegendary = true }, hero, shire);
        PlaceLand(player, 1);
        Assert.True(player.LandEntersTapped(shire));
        Assert.True(player.Hand.Remove(2));
        player.Resolve(2);
        Assert.False(player.LandEntersTapped(shire));
    }

    [Fact]
    public void LandEntersTapped_ShippedOpponentConditions_ExcludeSelfAndEliminatedSeats()
    {
        var center = TestLand with { Name = "Training Center" };
        var moor = TestLand with { Name = "Turbulent Moor" };
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [Land, center, moor]);
        decks[1] = Deck([Blank], [Land, Land, Land, Land]);
        decks[2] = Deck([Blank], [Land, Land, Land, Land]);
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        bool checkedEntry = false;
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var player = active.Player;
            PlaceLand(player, 1);
            for (int id = 1; id <= 4; id++)
            {
                PlaceLand(game.Seats[1].Player, id);
                if (id < 4)
                {
                    PlaceLand(game.Seats[2].Player, id);
                }
            }
            Assert.True(player.LandEntersTapped(moor));
            PlaceLand(game.Seats[2].Player, 4);
            Assert.False(player.LandEntersTapped(moor));
            game.Seats[3].Loss = new TableLoss(TableLossCause.Combat, 0, 40);
            Assert.False(player.LandEntersTapped(center));
            game.Seats[2].Loss = new TableLoss(TableLossCause.Combat, 0, 40);
            Assert.True(player.LandEntersTapped(center));
            Assert.True(player.LandEntersTapped(moor));
            checkedEntry = true;
        });
        Assert.True(checkedEntry);
    }

    [Theory]
    [InlineData(12, false, true, 12)]
    [InlineData(13, false, false, 10)]
    [InlineData(20, true, true, 20)]
    public void EnterLand_LocalPayLife_RespectsFloorAndForcedTap(int life, bool forceTapped, bool tapped, int remaining)
    {
        var rules = LocalRules("""
            { "card":"Local Coast", "note":"Pay three above twelve.", "landEntry":{
                "condition":"payLife", "count":3, "lifeFloor":12 } }
            """);
        var player = Player(rules, TestLand);
        ((GoldfishGame)player.Driver).Life = life;
        PlaceLand(player, 1, forceTapped);
        Assert.Equal((tapped, (double)remaining), (Assert.Single(player.Board).Tapped, player.Driver.Life));
    }

    [Theory]
    [InlineData(false, 8, true, 8)]
    [InlineData(false, 9, false, 7)]
    [InlineData(true, 20, true, 20)]
    public void EnterLand_BreedingPool_DisablingRestoresTappedFallback(bool disabled, int life, bool tapped, int remaining)
    {
        var rules = disabled
            ? LocalRules("""{"card":"Breeding Pool","enabled":false}""")
            : GoldfishCardRules.Default;
        var player = Player(rules, TestLand with { Name = "Breeding Pool", EntersUntapped = false });
        ((GoldfishGame)player.Driver).Life = life;
        PlaceLand(player, 1);
        Assert.Equal((tapped, (double)remaining), (Assert.Single(player.Board).Tapped, player.Driver.Life));
    }

    [Theory]
    [InlineData("""{"condition":"bogus"}""")]
    [InlineData("""{"condition":"minimumLands"}""")]
    [InlineData("""{"condition":"minimumBasicLands","count":-1}""")]
    [InlineData("""{"condition":"minimumLands","count":2,"types":["Island"]}""")]
    [InlineData("""{"condition":"minimumTypedLands","count":1}""")]
    [InlineData("""{"condition":"revealLand","types":[]}""")]
    [InlineData("""{"condition":"revealLand","types":["Swamp","Bog"]}""")]
    [InlineData("""{"condition":"revealLand","types":["Forest"],"count":1}""")]
    [InlineData("""{"condition":"legendaryCreature","count":1}""")]
    [InlineData("""{"condition":"minimumOpponents","count":1,"lifeFloor":8}""")]
    [InlineData("""{"condition":"payLife","count":2}""")]
    [InlineData("""{"condition":"payLife","count":0,"lifeFloor":8}""")]
    [InlineData("""{"condition":"payLife","count":2,"lifeFloor":8,"extra":true}""")]
    public void Load_InvalidLandEntry_RejectsRule(string entry)
    {
        var error = Assert.Throws<InvalidDataException>(() => LocalRules($$"""
            { "card":"Local Coast", "note":"Invalid condition.", "landEntry":{{entry}} }
            """));
        Assert.Contains("landEntry", error.Message);
    }

    [Fact]
    public void Profile_LandEntryOnArtifact_RejectsRule()
    {
        var rules = LocalRules("""
            { "card":"Local Coast", "note":"Not a land.", "landEntry":{ "condition":"legendaryCreature" } }
            """);
        var error = Assert.Throws<InvalidDataException>(() => GoldfishCardProfiler.Profile([
            new DeckCardEntry { Card = Card("Captain", "Legendary Creature", ""), Quantity = 1, IsCommander = true },
            new DeckCardEntry { Card = Card("Local Coast", "Artifact", ""), Quantity = 1 },
            new DeckCardEntry { Card = Card("Filler", "Artifact", ""), Quantity = 59 },
        ], cardRules: rules));
        Assert.Contains("Local Coast", error.Message);
    }

    private const string LifeEntry = "As this land enters, you may pay 3 life. If you don't, it enters tapped.";
    private const string Trawler = "Boggart Trawler // Boggart Bog";

    [Theory]
    [InlineData(Trawler, "B")]
    [InlineData("Witch Enchanter // Witch-Blessed Meadow", "W")]
    [InlineData("Shatterskull Smashing // Shatterskull, the Hammer Pass", "R")]
    public void EnterLand_ModalBack_BindsOneOptionalPayment(string name, string color)
    {
        var rules = GoldfishCardRules.Default;
        var card = Modal(name, color, LifeEntry, rules);
        Assert.False(card.IsLand);
        Assert.True(card.HasLandFace);
        Assert.False(Assert.Single(card.Lines, line => line.Text == LifeEntry).NeedsReading);
        Assert.True(card.Lines.First().NeedsReading);
        VerifyEntry(card, rules, 9, false, false, 6);
        VerifyEntry(card, rules, 8, false, true, 8);
        VerifyEntry(card, rules, 12, true, true, 12);

        var disabled = LocalRules($$"""{"card":"{{name}}","enabled":false}""");
        var off = Modal(name, color, LifeEntry, disabled);
        Assert.True(Assert.Single(off.Lines, line => line.Text == LifeEntry).NeedsReading);
        VerifyEntry(off, disabled, 12, false, true, 12);
    }

    [Theory]
    [InlineData("As this land enters, you may pay 4 life. If you don't, it enters tapped.")]
    [InlineData(LifeEntry + " Draw a card.")]
    [InlineData(LifeEntry + " (\"Another clause.\")")]
    public void Profile_MismatchedLifeBack_DoesNotOfferPayment(string text)
    {
        var rules = GoldfishCardRules.Default;
        var card = Modal(Trawler, "B", text, rules);
        Assert.True(card.Lines[1].NeedsReading);
        VerifyEntry(card, rules, 12, false, true, 12);
    }

    [Fact]
    public void Profile_LocalLifeBack_RequiresPrintedAmount()
    {
        const string name = "Spell // Local Coast";
        var rules = LocalRules("""
            {"card":"Spell // Local Coast","note":"A modal land.",
             "landEntry":{"condition":"payLife","count":3,"lifeFloor":10}}
            """);
        var card = Modal(name, "U", LifeEntry, rules);
        Assert.False(card.Lines[1].NeedsReading);
        VerifyEntry(card, rules, 11, false, false, 8);
        Assert.Throws<InvalidDataException>(() => Modal(name, "U", LifeEntry.Replace("3", "4"), rules));
    }

    private static GoldfishCard Modal(string name, string color, string line, GoldfishCardRules rules)
    {
        var names = name.Split(" // ");
        var source = Card(name, "Sorcery // Land", "", "{2}{U}", 3) with
        {
            Layout = "modal_dfc",
            ProducedMana = [color],
            CardFaces =
            [
                new() { Name = names[0], TypeLine = "Sorcery", ManaCost = "{2}{U}", OracleText = "An unsupported effect." },
                new() { Name = names[1], TypeLine = "Land", OracleText = line + "\n{T}: Add {" + color + "}." },
            ],
        };
        var (_, cards) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = source, Quantity = 1 }], rules);
        return Assert.Single(cards);
    }

    private static void VerifyEntry(GoldfishCard card, GoldfishCardRules rules, int life, bool forced, bool tapped, int left)
    {
        var player = Player(rules, card);
        ((GoldfishGame)player.Driver).Life = life;
        PlaceLand(player, 1, forced);
        Assert.Equal((tapped, (double)left), (Assert.Single(player.Board).Tapped, player.Driver.Life));
    }

    private static void PlaceLand(GoldfishPlayer player, int id, bool forceTapped = false)
    {
        Assert.True(player.Hand.Remove(id));
        player.EnterLand(id, forceTapped);
    }

    private static GoldfishPlayer Player(GoldfishCardRules rules, params GoldfishCard[] cards)
    {
        var deck = Deck([Blank], cards) with { CardRules = rules };
        var script = new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true };
        var player = new GoldfishGame(deck, null, 1, 0, new GoldfishStatistics(), script).Player!;
        player.Open();
        return player;
    }
}
