using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishDiscardManaTests
{
    private const string Familiar = "Skirge Familiar";
    private const string Witch = "Bog Witch";
    private const string Free = "Discard a card: Add {B}.";
    private const string Paid = "{B}, {T}, Discard a card: Add {B}{B}{B}.";
    private const string FreeLocal = "Local Ember";
    private const string PaidLocal = "Local Stream";
    private const string FreeLine = "Discard a card: Add {R}{R}.";
    private const string PaidLine = "{G}, {T}, Discard a card: Add {U}{U}{U}.";
    private const string FreeRule = $$"""
        { "card":"{{FreeLocal}}", "note":"Spare cards become red mana.", "abilities":[
          { "line":"{{FreeLine}}", "requires":"creature", "when":"activation", "kind":"discardMana",
            "tap":false, "color":"red", "count":2 }] }
        """;
    private const string PaidRule = $$"""
        { "card":"{{PaidLocal}}", "note":"Pay green, tap and discard for blue.", "abilities":[
          { "line":"{{PaidLine}}", "requires":"creature", "when":"activation", "kind":"discardMana",
            "tap":true, "cost":"{G}", "color":"blue", "count":3 }] }
        """;

    [Theory]
    [InlineData(Familiar, Free, false)]
    [InlineData(Familiar, Free, true)]
    [InlineData(Witch, Paid, false)]
    [InlineData(Witch, Paid, true)]
    public void Activate_BundledAbility_OnlyEnabledWhenBound(string name, string line, bool disabled)
    {
        var rules = disabled ? LocalRules($$"""{"card":"{{name}}","enabled":false}""") : GoldfishCardRules.Default;
        var card = Read(name, line, rules);
        Assert.Equal(disabled, Assert.Single(card.Lines).NeedsReading);
        var player = Open(card, rules, Blank);
        if (name == Witch)
        {
            player.Mana.Float(new Mana(ManaColor.Black, 1));
        }
        var goal = Pips(ManaColor.Black, name == Witch ? 3 : 1);
        Assert.Equal(!disabled, player.Mana.CanPayAfterDiscardMana(goal));
        Assert.Single(player.Hand);
        Assert.Equal(!disabled, player.Mana.TryActivateDiscardManaFor(goal));
        Assert.Equal(!disabled, player.Mana.Pay(goal));
        Assert.Equal(!disabled && name == Witch, player.Board[0].Tapped);
        Assert.Equal(disabled ? 0 : 1, player.DiscardManaActivations);
        Assert.Equal(disabled, player.Hand.Contains(2));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Activate_ImmediateMana_OnlyDiscardTriggersWaitForPriority(bool stack)
    {
        var rules = LocalRules(FreeRule);
        var card = Read(FreeLocal, FreeLine, rules);
        var listener = TableTestDecks.Creature("Listener", 1, new Effect(EffectKind.LifeGain, Trigger.OwnCardDiscarded, 1));
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [card, listener, Blank, Blank]) with { CardRules = rules };
        bool inActivation = false;
        var pilot = stack ? new GoldfishStackPilot { UseCardModels = true, BeforePriority = _ => Assert.False(inActivation) } : null;
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3], Script(), stackPilot: pilot);
        bool ran = false;
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            ran = true;
            var player = active.Player;
            player.Hand.Clear();
            player.Hand.AddRange([3, 4]);
            player.Resolve(1);
            player.Resolve(2);
            var source = player.Board[0];
            source.Tapped = true;
            var goal = Pips(ManaColor.Red, 4);
            double before = active.Life;
            for (int i = 1; i <= 2; i++)
            {
                inActivation = true;
                Assert.True(player.Mana.TryActivateDiscardManaFor(goal));
                Assert.Equal(i, player.DiscardManaActivations);
                Assert.Equal(2 - i, player.Hand.Count);
                Assert.True(player.Mana.Pay(Pips(ManaColor.Red, i * 2), spend: false));
                Assert.Equal(before + (stack ? i - 1 : i), active.Life);
                inActivation = false;
                pilot?.FinishModelAction();
                Assert.Equal(before + i, active.Life);
            }
            Assert.True(player.Mana.Pay(goal));
            Assert.True(source.Tapped);
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData("tapped")]
    [InlineData("sick")]
    [InlineData("excluded")]
    [InlineData("pending")]
    [InlineData("reserved")]
    [InlineData("unavailable")]
    [InlineData("wrongColor")]
    [InlineData("removed")]
    public void Forecast_InvalidPaidActivation_DoesNotSpendOrDiscard(string reason)
    {
        var rules = LocalRules(PaidRule);
        var player = Open(Read(PaidLocal, PaidLine, rules), rules, Blank);
        var source = player.Board[0];
        if (reason == "sick")
        {
            player.Board.Clear();
            player.Resolve(1);
        }
        if (reason == "removed")
        {
            player.Remove(source);
        }
        source.Tapped = reason == "tapped";
        var color = reason == "wrongColor" ? ManaColor.Red : ManaColor.Green;
        player.Mana.Float(new Mana(color, 1));
        int excluded = reason == "excluded" ? 2 : -1;
        int[] pending = reason == "pending" ? [2] : [];
        int[] unavailable = reason == "unavailable" ? [1] : [];
        Cost? reserve = reason == "reserved" ? Pips(ManaColor.Green, 1) : null;
        var goal = Pips(ManaColor.Blue, 3);
        Assert.False(player.Mana.CanPayAfterDiscardMana(goal, reserve: reserve, excluded: excluded, pending: pending, unavailable: unavailable));
        Assert.False(player.Mana.TryActivateDiscardManaFor(goal, reserve: reserve, excluded: excluded, pending: pending, unavailable: unavailable));
        Assert.Equal(0, player.DiscardManaActivations);
        Assert.Single(player.Hand);
        Assert.True(player.Mana.Pay(Pips(color, 1)));
        Assert.Equal(reason == "tapped", source.Tapped);
    }

    [Fact]
    public void Activate_DualSeedRepricedAfterForecast_NoDoubleUseOrStalePayment()
    {
        var rules = LocalRules(PaidRule);
        var dual = Land with { LandMana = new Mana(ManaColor.Green | ManaColor.Red, 1) };
        var player = Open(Read(PaidLocal, PaidLine, rules), rules, Blank, dual);
        player.Hand.Remove(3);
        player.EnterLand(3);
        var source = player.Board[0];
        var seed = player.Board[1];
        var goal = Pips(ManaColor.Blue, 3);
        Assert.False(player.Mana.TryActivateDiscardManaFor(new Cost
        {
            Symbols = [.. goal.Symbols, new Symbol(ManaColor.Red)],
        }));
        Assert.True(player.Mana.CanPayAfterDiscardMana(goal));
        Assert.False(seed.Tapped);
        player.Tap(seed);
        Assert.False(player.Mana.TryActivateDiscardManaFor(goal));
        Assert.False(source.Tapped);
        Assert.Single(player.Hand);
        seed.Tapped = false;
        Assert.True(player.Mana.TryActivateDiscardManaFor(goal));
        Assert.True(source.Tapped);
        Assert.True(seed.Tapped);
        Assert.Empty(player.Hand);
        Assert.True(player.Mana.Pay(goal));
        Assert.Equal(0, player.Mana.Available);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Activate_AlreadyAffordable_DoesNotSpendExtraDiscard(bool paid)
    {
        var card = Read(paid ? Witch : Familiar, paid ? Paid : Free, GoldfishCardRules.Default);
        var player = Open(card, GoldfishCardRules.Default, Blank);
        player.Mana.Float(new Mana(ManaColor.Black, 1));
        Assert.False(player.Mana.TryActivateDiscardManaFor(Pips(ManaColor.Black, 1)));
        Assert.Single(player.Hand);
        Assert.False(player.Board[0].Tapped);
        Assert.Equal(1, player.Mana.Available);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PrepareDraw_PaidDiscard_OnlyBridgesFullPermanentShortfall(bool enough)
    {
        var source = Read(Witch, Paid, GoldfishCardRules.Default);
        var watcher = TableTestDecks.Creature("Observer", 1, new Effect(EffectKind.LifeGain, Trigger.Continuous, 1) { RequiresDescendEight = true });
        var player = Open(source, GoldfishCardRules.Default, watcher, Land, Land, Land, Land, Land, Land, Land, Land);
        player.Hand.Remove(2);
        player.Resolve(2);
        player.Draw(3);
        for (int id = 3; id < (enough ? 10 : 9); id++)
        {
            player.DiscardCard(id);
        }
        player.Mana.Float(new Mana(ManaColor.Black, 1));
        player.Mana.PrepareRevenantDraw();
        Assert.Equal(enough, player.HasDescendEight);
        Assert.Equal(enough ? 1 : 0, player.DiscardManaActivations);
        Assert.Equal(enough, player.Board[0].Tapped);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Activate_TwoManaOutlets_UsesFewestSpareCards(bool hasSeed)
    {
        var rules = GoldfishCardRules.Default;
        var player = Open(Read(Familiar, Free, rules), rules, Read(Witch, Paid, rules), Blank, Blank);
        Assert.True(player.Hand.Remove(2));
        player.Board.Add(new GoldfishPlayer.Permanent(player.Card(2), 2, -1, false, false, 1));
        var goal = Pips(ManaColor.Black, 3);
        if (hasSeed)
        {
            player.Mana.Float(new Mana(ManaColor.Black, 1));
        }
        else
        {
            Assert.True(player.Mana.TryActivateDiscardManaFor(goal));
            Assert.Equal(1, player.Mana.Available);
        }
        Assert.True(player.Mana.TryActivateDiscardManaFor(goal));
        Assert.True(player.Mana.Pay(goal));
        Assert.True(player.Board[1].Tapped);
        Assert.Equal(hasSeed ? 1 : 2, player.DiscardManaActivations);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Activate_TwoOutletsAndOneSeed_FundFourBlackWithExactDiscardCount(bool floating)
    {
        var rules = GoldfishCardRules.Default;
        var swamp = Land with { Name = "Swamp", LandMana = new Mana(ManaColor.Black, 1), LandTypes = ManaColor.Black };
        var player = Open(Read(Familiar, Free, rules), rules, Read(Witch, Paid, rules), Blank, Blank, swamp);
        Assert.True(player.Hand.Remove(2));
        Assert.True(player.Hand.Remove(5));
        var tappedOutlet = new GoldfishPlayer.Permanent(player.Card(2), 2, -1, false, false, 1);
        player.Board.Add(tappedOutlet);
        if (floating)
        {
            player.Mana.Float(new Mana(ManaColor.Black, 1));
        }
        else
        {
            player.EnterLand(5);
        }

        var goal = Pips(ManaColor.Black, 4);
        Assert.False(player.Mana.CanPayAfterDiscardMana(goal, pending: [4]));
        Assert.True(player.Mana.CanPayAfterDiscardMana(goal));
        Assert.False(tappedOutlet.Tapped);
        Assert.Equal(2, player.Hand.Count);
        Assert.Equal(1, player.Mana.Available);
        Assert.True(player.Mana.TryActivateDiscardManaFor(goal));
        Assert.Single(player.Hand);
        Assert.True(player.Mana.TryActivateDiscardManaFor(goal));
        Assert.True(tappedOutlet.Tapped);
        Assert.Empty(player.Hand);
        Assert.Equal(2, player.DiscardManaActivations);
        Assert.True(player.Mana.Pay(goal));
        Assert.Equal(0, player.Mana.Available);
    }

    [Fact]
    public void PrepareDraw_TwoPaidOutlets_BridgesOnlyWhenBothCanBePaid()
    {
        var rules = GoldfishCardRules.Default;
        var source = Read(Witch, Paid, rules);
        var watcher = TableTestDecks.Creature("Observer", 1, new Effect(EffectKind.LifeGain, Trigger.Continuous, 1) { RequiresDescendEight = true });
        var player = Open(source, rules, watcher, source, Land, Land, Land, Land, Land, Land, Land, Land);
        player.Hand.Remove(2);
        player.Resolve(2);
        Assert.True(player.Hand.Remove(3));
        player.Board.Add(new GoldfishPlayer.Permanent(player.Card(3), 3, -1, false, false, 1));
        player.Draw(4);
        for (int id = 4; id <= 9; id++)
        {
            player.DiscardCard(id);
        }
        player.Mana.PrepareRevenantDraw();
        Assert.Equal(0, player.DiscardManaActivations);
        player.Mana.Float(new Mana(ManaColor.Black, 1));
        player.Mana.PrepareRevenantDraw();
        Assert.True(player.HasDescendEight);
        Assert.Equal(2, player.DiscardManaActivations);
        Assert.Equal(5, player.Mana.Available);
    }

    [Fact]
    public void Load_IncoherentDiscardMana_RejectsDefinitionOrProfile()
    {
        Assert.Throws<InvalidDataException>(() => LocalRules(PaidRule.Replace("\"tap\":true", "\"tap\":false")));
        Assert.Throws<InvalidDataException>(() => LocalRules(PaidRule.Replace("\"{G}\"", "\"{R}\"")));
        Assert.Throws<InvalidDataException>(() => LocalRules(PaidRule.Replace("\"count\":3", "\"count\":2")));
        Assert.Throws<InvalidDataException>(() => LocalRules(PaidRule.Replace("\"blue\"", "\"green\"")));
        var rules = LocalRules(PaidRule);
        Assert.Throws<InvalidDataException>(() => Read(PaidLocal, PaidLine.Replace("{G}", "{R}"), rules));
        Assert.Throws<InvalidDataException>(() => Read(PaidLocal, PaidLine, rules, "Enchantment"));
    }

    private static GoldfishCard Read(string name, string line, GoldfishCardRules rules, string type = "Creature")
    {
        var deck = GoldfishCardProfiler.Profile([
            new DeckCardEntry { Card = Card("Captain", "Legendary Creature", ""), Quantity = 1, IsCommander = true },
            new DeckCardEntry { Card = Card(name, type, line, "{2}", 2), Quantity = 1 },
            new DeckCardEntry { Card = Card("Filler", "Artifact", ""), Quantity = 59 },
        ], cardRules: rules);
        return Assert.Single(deck.Library, candidate => candidate.Name == name);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PrepareDraw_PaidOutlet_LeavesAnswerManaUntapped(bool extraSwamp)
    {
        var source = Read(Witch, Paid, GoldfishCardRules.Default);
        var watcher = TableTestDecks.Creature("Watcher", 1,
            new Effect(EffectKind.LifeGain, Trigger.Continuous, 1) { RequiresDescendEight = true });
        var swamp = Land with { Name = "Swamp", LandMana = new Mana(ManaColor.Black, 1), LandTypes = ManaColor.Black };
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [source, watcher, swamp, swamp, Land, Land, Land, Land, Land, Land, Land, Land]);
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3], Script());
        bool ran = false;
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            ran = true;
            var player = active.Player;
            player.Draw(5);
            player.Hand.Clear();
            player.Hand.Add(5);
            player.Board.Add(new GoldfishPlayer.Permanent(source, 1, -1, false, false, 1));
            player.Resolve(2);
            player.EnterLand(3);
            if (extraSwamp)
            {
                player.EnterLand(4);
            }
            for (int id = 6; id <= 12; id++)
            {
                player.RecordGraveyardCard(id);
            }
            player.Mana.PrepareRevenantDraw(Pips(ManaColor.Black, 1));
            Assert.Equal(extraSwamp, player.HasDescendEight);
            Assert.Equal(extraSwamp ? 1 : 0, player.DiscardManaActivations);
            Assert.Single(player.Board, piece => piece.Land && !piece.Tapped);
        });
        Assert.True(ran);
    }

    [Fact]
    public void Activate_NoSeed_UsesRepeatableManaBeforeAndAfterTapOutlet()
    {
        var rules = GoldfishCardRules.Default;
        var player = Open(Read(Familiar, Free, rules), rules, Read(Witch, Paid, rules), Blank, Blank, Blank);
        Assert.True(player.Hand.Remove(2));
        var tappedOutlet = new GoldfishPlayer.Permanent(player.Card(2), 2, -1, false, false, 1);
        player.Board.Add(tappedOutlet);
        var goal = Pips(ManaColor.Black, 4);
        Assert.False(player.Mana.CanPayAfterDiscardMana(goal, pending: [5]));
        Assert.True(player.Mana.CanPayAfterDiscardMana(goal));
        Assert.Equal(3, player.Hand.Count);
        Assert.False(tappedOutlet.Tapped);
        for (int count = 0; count < 3; count++)
        {
            Assert.True(player.Mana.TryActivateDiscardManaFor(goal));
        }
        Assert.True(tappedOutlet.Tapped);
        Assert.Empty(player.Hand);
        Assert.True(player.Mana.Pay(goal));
    }

    [Fact]
    public void Forecast_DuplicateRepeatableAbilities_StillFindsFiveDiscardSequence()
    {
        var rules = GoldfishCardRules.Default;
        var free = Read(Familiar, Free, rules);
        var witch = Read(Witch, Paid, rules);
        var player = Open(free, rules, witch, Blank, Blank, Blank, Blank, Blank);
        Assert.True(player.Hand.Remove(2));
        player.Board.Add(new GoldfishPlayer.Permanent(witch, 2, -1, false, false, 1));
        player.Board.Add(new GoldfishPlayer.Permanent(free, -1, -1, false, false, 1));
        player.Board.Add(new GoldfishPlayer.Permanent(free, -1, -1, false, false, 1));
        Assert.Equal(5, player.Hand.Count);
        Assert.True(player.Mana.CanPayAfterDiscardMana(Pips(ManaColor.Black, 6)));
        Assert.False(player.Mana.CanPayAfterDiscardMana(Pips(ManaColor.Black, 7)));
        Assert.Equal(5, player.Hand.Count);
        Assert.All(player.Board, source => Assert.False(source.Tapped));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    [InlineData(3, true)]
    public void Forecast_TwoPaidDiscardOutlets_CannotReserveTheSeedTreasure(int treasures, bool tapSeed)
    {
        const string grant = "Tap an untapped artifact you control: Add {B}.";
        var rules = tapSeed ? LocalRules("""
            {"card":"Keeper","note":"Tap artifacts for black mana.",
             "artifactMana":{"line":"Tap an untapped artifact you control: Add {B}.","color":"black"}}
            """) : GoldfishCardRules.Default;
        var keeper = Read("Keeper", tapSeed ? grant : grant.Replace("{B}", "{U}"), rules);
        var witch = Read(Witch, Paid, rules);
        var player = Open(witch, rules, witch, keeper, Blank, Blank);
        foreach (int id in new[] { 2, 3 })
        {
            Assert.True(player.Hand.Remove(id));
            player.Board.Add(new GoldfishPlayer.Permanent(player.Card(id), id, -1, false, false, 1));
        }
        player.MakeTokens(GoldfishTokenType.Treasure, treasures);

        // One Treasure funds the first activation. One of its three black mana funds the second.
        var goal = Pips(ManaColor.Black, 5);
        var reserve = Pips(ManaColor.Green, 2);
        bool enough = treasures == 3;
        Assert.Equal(enough, player.Mana.CanPayAfterDiscardMana(goal, reserve: reserve));
        Assert.Equal(treasures, player.Mana.Treasure);
        Assert.Equal(2, player.Hand.Count);
        Assert.All(player.Board, source => Assert.False(source.Tapped));
        Assert.Equal(enough, player.Mana.TryActivateDiscardManaFor(goal, reserve: reserve));
        if (!enough)
        {
            Assert.Equal(2, player.Hand.Count);
            Assert.Equal(treasures, player.Mana.Treasure);
            Assert.Equal(0, player.DiscardManaActivations);
            Assert.All(player.Board, source => Assert.False(source.Tapped));
            return;
        }

        Assert.True(player.Mana.TryActivateDiscardManaFor(goal, reserve: reserve));
        Assert.Equal(2, player.DiscardManaActivations);
        Assert.Empty(player.Hand);
        Assert.True(player.Mana.Pay(goal, reserve: reserve));
        Assert.True(player.Mana.Pay(reserve));
        Assert.Equal(0, player.Mana.Available);
    }

    private static Cost Pips(ManaColor color, int count) => new() { Symbols = Enumerable.Repeat(new Symbol(color), count).ToArray() };

    private static GoldfishScript Script() => new() { KeepOpeningHand = true, KeepDeckOrder = true };

    private static GoldfishPlayer Open(GoldfishCard card, GoldfishCardRules rules, params GoldfishCard[] rest)
    {
        var deck = Deck([Blank], [card, .. rest]) with { CardRules = rules };
        var player = new GoldfishGame(deck, null, 1, 0, new GoldfishStatistics(), Script()).Player!;
        player.Open();
        player.Hand.RemoveAll(id => id > rest.Length + 1);
        Assert.True(player.Hand.Remove(1));
        player.Board.Add(new GoldfishPlayer.Permanent(player.Card(1), 1, -1, false, false, 1));
        return player;
    }
}
