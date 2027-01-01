using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishCastingRestrictionTests
{
    private const string Limit = "Each player can't cast more than one spell each turn.";
    private const string Hands = "Your opponents can't cast spells from anywhere other than their hands.";
    private const string Voice = "Your opponents can't cast spells during your turn.";
    private const string Abolisher = "During your turn, your opponents can't cast spells or activate abilities of artifacts, creatures, or enchantments.";
    private const string Rule = """
        {"card":"New Warden","note":"One spell.","castingRestriction":{
          "line":"Each player can't cast more than one spell each turn.","players":"each","spell":"any","limitPerTurn":1}}
        """;

    private static GoldfishCard Counter => Assert.Single(
        Profile(Card("Counterspell", "Instant", "Counter target spell.", "{U}{U}", 2)).Library, card => card.Name == "Counterspell");

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(true, false, true)]
    public void Cast_ActiveRestriction_BlocksCounterspellUntilDisabled(bool stack, bool disabled, bool alternate)
    {
        string name = alternate ? "Guild Advocate" : "Grand Abolisher";
        var rules = disabled ? LocalRules("""{"card":"Grand Abolisher","enabled":false}""") : GoldfishCardRules.Default;
        var guard = Read(name, Abolisher, rules);
        var threat = TableTestDecks.Creature("Expensive threat", 5) with { ManaValue = 6 };
        var decks = TableTestDecks.Create();
        decks[0] = Deck([guard], [threat]) with { CardRules = rules };
        decks[1] = Deck([Blank], [Counter]);
        Run(decks, stack, (player, opponent) =>
        {
            player.Resolve(0);
            opponent.Mana.Float(new Mana(ManaColor.Blue, 2));
            Assert.Equal(disabled, opponent.MayCast(1));
            player.Cast(1, free: true);
            Assert.Equal(disabled, !opponent.Hand.Contains(1));
            Assert.Equal(disabled ? 0 : 2, opponent.Mana.Available);
            Assert.Equal(!disabled, player.Board.Any(piece => piece.Id == 1));
            player.Remove(player.Board.Single(piece => piece.Id == 0));
            Assert.True(opponent.MayCast(1));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_CounteredSpell_StillCountsTowardBothPlayersLimits(bool stack)
    {
        var guard = Read("Eidolon of Rhetoric", Limit, GoldfishCardRules.Default);
        var threat = TableTestDecks.Creature("Expensive threat", 5) with { ManaValue = 6 };
        var decks = TableTestDecks.Create();
        decks[0] = Deck([guard], [threat, threat]);
        decks[1] = Deck([Blank], [Counter, Counter]);
        Run(decks, stack, (player, opponent) =>
        {
            player.Resolve(0);
            opponent.Mana.Float(new Mana(ManaColor.Blue, 4));
            player.Cast(1, free: true);
            Assert.DoesNotContain(player.Board, piece => piece.Id == 1);
            Assert.Equal(1, player.SpellsCastThisTurn);
            Assert.Equal(1, opponent.SpellsCastThisTurn);
            Assert.False(player.Cast(2, free: true));
            Assert.False(opponent.MayCast(2));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_LimitsApplyToFreeSpellsAndNonHandOrigins(bool stack)
    {
        var guard = Read("Archive Warden", Limit + "\n" + Hands, GoldfishCardRules.Default);
        var spell = TableTestDecks.Creature("Bear", 2);
        var decks = TableTestDecks.Create();
        decks[0] = Deck([spell], [spell, spell, Blank, Blank, Blank, Blank, Blank, spell]);
        decks[1] = Deck([guard], []);
        Run(decks, stack, (player, opponent) =>
        {
            opponent.Resolve(0);
            Assert.False(player.Cast(0, free: true));
            Assert.False(player.Cast(8, free: true, fromTop: true));
            Assert.Equal(8, player.TopCard);
            Assert.Equal(0, player.SpellsCastThisTurn);
            Assert.True(player.Cast(1, free: true));
            Assert.False(player.Cast(2, free: true));
            Assert.Contains(2, player.Hand);
            opponent.Remove(Assert.Single(opponent.Board));
            Assert.True(player.Cast(2, free: true));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Discover_HandOnlyRestriction_PutsUncastCardIntoHand(bool stack)
    {
        var guard = Read("Drannith Magistrate", Hands, GoldfishCardRules.Default);
        var hit = TableTestDecks.Creature("Discovery", 2) with { ManaValue = 1 };
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [Blank, Blank, Blank, Blank, Blank, Blank, Blank, hit, hit]);
        decks[1] = Deck([guard], []);
        Run(decks, stack, (player, opponent) =>
        {
            opponent.Resolve(0);
            player.Discover(1);
            Assert.Contains(8, player.Hand);
            Assert.Equal(0, player.SpellsCastThisTurn);
            Assert.Empty(player.Board);
            opponent.Remove(Assert.Single(opponent.Board));
            player.Discover(1);
            Assert.DoesNotContain(9, player.Hand);
            Assert.Equal(9, Assert.Single(player.Board).Id);
            Assert.Equal(1, player.SpellsCastThisTurn);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Warp_SpellLimitReached_LeavesManaAndSpellUnspent(bool stack)
    {
        var guard = Read("Eidolon of Rhetoric", Limit, GoldfishCardRules.Default);
        var crew = TableTestDecks.Creature("Pilot", 2);
        var ship = new GoldfishCard
        {
            Name = "Station",
            IsPermanent = true,
            Types = CardType.Artifact | CardType.Spacecraft,
            Station = new StationProfile([3], 3),
        };
        var option = TableTestDecks.Creature("Warp option", 2) with { WarpCost = new Cost { Generic = 1 } };
        var decks = TableTestDecks.Create();
        decks[0] = Deck([guard], [crew, option, ship]);
        Run(decks, stack, (player, _) =>
        {
            player.Resolve(0);
            Assert.True(player.Hand.Remove(3));
            player.Resolve(3);
            Assert.True(player.Cast(1, free: true));
            player.Mana.Float(new Mana(ManaColor.Blue, 1));
            Assert.True(GoldfishStation.CanAddCharge(player));
            Assert.Null(player.Policy.Warp());
            Assert.Contains(2, player.Hand);
            Assert.Equal(1, player.Mana.Available);
            player.Remove(player.Board.Single(piece => piece.Id == 0));
            Assert.NotNull(player.Policy.Warp());
            Assert.Equal(0, player.Mana.Available);
        });
    }

    [Fact]
    public void Profile_PrintingUnderAnotherName_SharesExactLineWithHonestCoverage()
    {
        var rules = LocalRules(Rule);
        var card = Read("New Warden", Limit.Replace('\'', '’'), rules);
        Assert.Equal(GoldfishLineStatus.Read, Assert.Single(card.Lines).Status);
        var partial = Read("New Advocate", Abolisher, rules);
        Assert.Equal(GoldfishLineStatus.PartlyRead, Assert.Single(partial.Lines).Status);
        Assert.Equal(GoldfishLineStatus.Read, Assert.Single(Read("New Voice", Voice, rules).Lines).Status);
        Assert.Throws<InvalidDataException>(() => Read("New Warden", Limit + " A different instruction.", rules));
        Assert.Throws<InvalidDataException>(() => Read("New Warden", Limit, rules, "Instant"));
        Assert.Equal(GoldfishLineStatus.Unread, Assert.Single(Read("Grand Abolisher", Abolisher,
            LocalRules("""{"card":"Grand Abolisher","enabled":false}""")).Lines).Status);
    }

    [Theory]
    [InlineData("any", "nonartifact")]
    [InlineData("any", "unknown")]
    [InlineData("each\"", "opponents\"")]
    [InlineData(":1}", ":2}")]
    [InlineData(":1}", ":0}")]
    [InlineData(":1}", ":\"1\"}")]
    [InlineData(":1}", ":1,\"share\":true}")]
    [InlineData(":1}", ":1,\"onlyFrom\":\"hand\"}")]
    [InlineData("one spell", "one creature spell")]
    public void Load_InvalidRestrictionOrMismatchedLine_FailsClosed(string from, string to)
    {
        Assert.Throws<InvalidDataException>(() => LocalRules(Rule.Replace(from, to)));
    }

    [Fact]
    public void Load_GrandAbolisherWithoutItsActivationRider_FailsClosed()
    {
        Assert.Throws<InvalidDataException>(() => LocalRules($$"""
            {"card":"Grand Abolisher","note":"Wrong instruction.",
             "castingRestriction":{"line":"{{Abolisher}}","players":"opponents","during":"yourTurn"} }
            """));
    }

    [Fact]
    public void Profile_DisablingOneName_DoesNotDisableMatchingPrintings()
    {
        var rules = LocalRules("""{"card":"Eidolon of Rhetoric","enabled":false}""");
        Assert.Equal(GoldfishLineStatus.Unread, Assert.Single(Read("Eidolon of Rhetoric", Limit, rules).Lines).Status);
        var law = Read("Rule of Law", Limit, rules, "Enchantment");
        Assert.Equal(GoldfishLineStatus.Read, Assert.Single(law.Lines).Status);
        Assert.True(law.HasModelledRole);
        Assert.Equal(GoldfishLineStatus.Unread, Assert.Single(Read("Unrelated", Limit + " A different instruction.", rules).Lines).Status);
    }

    private static GoldfishCard Read(string name, string text, GoldfishCardRules rules, string type = "Creature — Human")
    {
        var source = Card(name, type, text, "{W}{W}", 2) with { Power = "2" };
        var (_, cards) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = source, Quantity = 1 }], rules);
        return Assert.Single(cards);
    }

    private static void Run(GoldfishDeck[] decks, bool stack, Action<GoldfishPlayer, GoldfishPlayer> test)
    {
        var pilot = stack ? new GoldfishStackPilot { UseCardModels = true } : null;
        pilot?.UseTablePolicy();
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        bool ran = false;
        game.Run(default, seat =>
        {
            if (game.Turn == 1)
            {
                test(seat.Player, game.Seats[1].Player);
                ran = true;
            }
        });
        Assert.True(ran);
    }
}
