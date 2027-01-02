using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishRitualRuleTests
{
    private const string Cabal = "Cabal Ritual";
    private const string Songs = "Songs of the Damned";
    private const string Culling = "Culling the Weak";
    private const string Rain = "Rain of Filth";
    private static readonly GoldfishCard Victim = TableTestDecks.Creature("Victim", 1);

    [Theory]
    [InlineData(Cabal, false, 6, 3)]
    [InlineData(Cabal, false, 7, 5)]
    [InlineData(Cabal, true, 7, 5)]
    [InlineData("Local Threshold", true, 6, 2)]
    [InlineData("Local Threshold", true, 7, 6)]
    public void Cast_Threshold_UsesGraveyardBeforeResolvingSpellEntersIt(string name, bool sparse, int milled, int expected)
    {
        var rules = name == Cabal ? GoldfishCardRules.Default
            : Local(name, """{"color":"red","amount":2,"thresholdAmount":6}""");
        var ritual = sparse ? Instant(name, 2) : Printed(name, rules);
        var player = Player(rules, ritual);
        player.MillFromTop(milled);
        Assert.Equal(milled, player.Graveyard.Count);

        var color = name == Cabal ? ManaColor.Black : ManaColor.Red;
        Assert.Equal(new Mana(color, expected), player.RitualForecast(player.Card(1)));
        CastPaid(player, ritual, 2);
        AssertOutput(player, color, expected);
    }

    [Theory]
    [InlineData(Songs, false, 0)]
    [InlineData(Songs, false, 2)]
    [InlineData(Songs, true, 2)]
    [InlineData("Local Requiem", true, 2)]
    public void Cast_GraveyardCount_UsesOnlyCreatureCardsAtResolution(string name, bool sparse, int creatures)
    {
        var rules = name == Songs ? GoldfishCardRules.Default
            : Local(name, """{"color":"red","amount":"creatureCardsInGraveyard"}""");
        var ritual = sparse ? Instant(name) : Printed(name, rules);
        var player = Player(rules, ritual, Victim, Victim, Land);
        player.DiscardCard(4);
        player.MillFromTop(3);
        Assert.Equal(0, player.RitualForecast(player.Card(1)).Amount);
        for (int i = 0; i < creatures; i++)
        {
            player.DiscardCard(i + 2);
        }

        Assert.Equal(creatures, player.RitualForecast(player.Card(1)).Amount);
        CastPaid(player, ritual, 1);
        AssertOutput(player, name == Songs ? ManaColor.Black : ManaColor.Red, creatures);
    }

    [Theory]
    [InlineData(Culling, false, 4)]
    [InlineData(Culling, true, 4)]
    [InlineData("Local Offering", true, 3)]
    public void Cast_SacrificeCost_RequiresAndConsumesCreature(string name, bool sparse, int amount)
    {
        var rules = name == Culling ? GoldfishCardRules.Default
            : Local(name, """{"color":"red","amount":3,"additionalCost":"sacrificeCreature"}""");
        var ritual = sparse ? Instant(name) : Printed(name, rules);
        var player = Player(rules, ritual, Victim);
        player.Mana.Float(new Mana(ManaColor.Black, 1));
        Assert.False(player.MayCast(1));
        Assert.Null(player.Mana.PlanRituals(new Cost { Generic = amount }));
        Assert.False(player.Cast(1, free: true));
        Assert.Contains(1, player.Hand);
        Assert.Equal(1, player.Mana.Available);

        Assert.True(player.Hand.Remove(2));
        player.Resolve(2);
        Assert.True(player.MayCast(1));
        Assert.True(player.Mana.Pay(ritual.CastingCost));
        Assert.True(player.Cast(1));
        Assert.Empty(player.Board);
        Assert.Contains(2, player.Graveyard);
        AssertOutput(player, name == Culling ? ManaColor.Black : ManaColor.Red, amount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_LandSacrifice_OnlyGrantsLandsPresentAtResolution(bool stack)
    {
        var ritual = Printed(Rain, GoldfishCardRules.Default);
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [ritual, Land, Land, ritual]);
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true },
            stackPilot: stack ? new GoldfishStackPilot { UseCardModels = true } : null);
        var p = game.Seats[0].Player;
        bool ran = false;
        game.Run(default, _ =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            ran = true;
            Assert.True(p.Hand.Remove(2));
            p.EnterLand(2, forceTapped: true);
            Assert.True(p.Cast(1, free: true));
            Assert.True(p.Hand.Remove(3));
            p.EnterLand(3, forceTapped: true);
            Assert.Equal(1, p.Mana.Available);
            Assert.False(p.Mana.Pay(Pips(ManaColor.Black, 2), spend: false));
            Assert.Equal(1, p.RitualForecast(ritual).Amount);
            Assert.True(p.Mana.Pay(Pips(ManaColor.Black, 1)));
            Assert.Equal(3, Assert.Single(p.Board).Id);
            Assert.False(p.Mana.Pay(Pips(ManaColor.Black, 1)));
            Assert.True(p.Cast(4, free: true));
            Assert.Equal(0, p.RitualForecast(ritual).Amount);
            Assert.True(p.Mana.Pay(Pips(ManaColor.Black, 1)));
            Assert.Empty(p.Board);
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(Rain, false, false)]
    [InlineData(Rain, false, true)]
    [InlineData(Rain, true, false)]
    [InlineData("Local Downpour", true, true)]
    public void Cast_LandSacrifice_PaysForSpellBeforeGrantAndExpiresNextTurn(string name, bool sparse, bool stack)
    {
        var rules = name == Rain ? GoldfishCardRules.Default
            : Local(name, """{"color":"red","untilEndOfTurn":"sacrificeLand"}""");
        var ritual = sparse ? Instant(name) : Printed(name, rules);
        var swamp = Land with { Name = "Swamp", LandMana = new Mana(ManaColor.Black, 1), LandTypes = ManaColor.Black };
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [ritual, Land, swamp]) with { CardRules = rules };
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true },
            stackPilot: stack ? new GoldfishStackPilot { UseCardModels = true } : null);
        bool checkedExpiry = false;
        var player = game.Seats[0].Player;
        var color = name == Rain ? ManaColor.Black : ManaColor.Red;
        game.Run(default, _ =>
        {
            if (game.Turn == 1)
            {
                Assert.True(player.Hand.Remove(2));
                player.EnterLand(2, forceTapped: true);
                Assert.False(player.Mana.Pay(ritual.CastingCost, spend: false));
                Assert.True(player.Hand.Remove(3));
                player.EnterLand(3);
                Assert.True(player.Mana.Pay(ritual.CastingCost));
                Assert.Equal(0, player.Mana.Available);
                Assert.True(player.Cast(1));
                Assert.Equal(2, player.Mana.Available);
                Assert.True(player.Mana.Pay(Pips(color, 2), spend: false));
                Assert.False(player.Mana.Pay(Pips(color, 3)));
                Assert.Equal(2, player.Board.Count);
                Assert.True(player.Mana.Pay(Pips(color, 1)));
                Assert.Single(player.Board);
                Assert.Single(player.Graveyard, id => id is 2 or 3);
                Assert.True(player.Mana.Pay(Pips(color, 1), spend: false));
                game.ExpireTurnEffects();
                // Cleanup priority, if needed, still has the same turn number.
                Assert.Equal(1, game.Turn);
                Assert.False(player.Mana.Pay(Pips(color, 1), spend: false));
            }
            if (game.Turn == 2)
            {
                Assert.True(Assert.Single(player.Board).Tapped);
                Assert.False(player.Mana.Pay(Pips(color, 1)));
                checkedExpiry = true;
            }
        });
        Assert.True(checkedExpiry);
    }

    [Theory]
    [InlineData(Cabal)]
    [InlineData(Songs)]
    [InlineData(Culling)]
    [InlineData(Rain)]
    public void Cast_DisabledPrintedRitual_GrantsNoManaOrSacrifice(string name)
    {
        var rules = LocalRules($$"""{"card":"{{name}}","enabled":false}""");
        var ritual = Printed(name, rules);
        // Keep graveyard tracking active independently of the disabled ritual.
        var payoff = Victim with { Effects = [new Effect(EffectKind.LifeGain, Trigger.Resolution, 1) { MinimumGraveyardPermanents = 8 }] };
        var player = Player(rules, ritual, payoff, Victim, Land);
        player.DiscardCard(2);
        player.MillFromTop(6);
        Assert.Equal(7, player.Graveyard.Count);
        Assert.True(player.Hand.Remove(3));
        player.Resolve(3);
        Assert.True(player.Hand.Remove(4));
        player.EnterLand(4, forceTapped: true);

        Assert.Equal(0, player.RitualForecast(player.Card(1)).Amount);
        CastPaid(player, ritual, name == Cabal ? 2 : 1);
        Assert.Equal(0, player.Mana.Available);
        Assert.False(player.Mana.Pay(Pips(ManaColor.Black, 1)));
        Assert.Equal(2, player.Board.Count);
    }

    [Theory]
    [InlineData("""{"color":"black","thresholdAmount":5}""")]
    [InlineData("""{"color":"black","untilEndOfTurn":"sacrificeLand","amount":1}""")]
    [InlineData("""{"color":"red","amount":"creatureCardsInGraveyard","thresholdAmount":5}""")]
    [InlineData("""{"color":"black","amount":4,"additionalCost":"sacrificeAll"}""")]
    [InlineData("""{"color":"gold","amount":1}""")]
    public void Load_InvalidRitual_RejectsRule(string fields)
    {
        var error = Assert.Throws<InvalidDataException>(() => Local("Local Ritual", fields));
        Assert.Contains("ritual", error.Message);
    }

    [Fact]
    public void Profile_LocalRitualOnArtifact_RejectsRule()
    {
        var rules = Local("Local Ritual", """{"color":"red","amount":4}""");
        var entry = new DeckCardEntry { Card = Card("Local Ritual", "Artifact", ""), Quantity = 1 };
        var error = Assert.Throws<InvalidDataException>(() => rules.Validate([entry]));
        Assert.Contains("ritual", error.Message);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void PlanRituals_TwoSacrificeCosts_RequiresDistinctCreatures(int creatures)
    {
        const string name = "Second offering";
        var rules = Local(name, """{"color":"black","amount":3,"additionalCost":"sacrificeCreature"}""");
        var player = Player(rules, Instant(Culling), Instant(name), Victim, Victim);
        for (int id = 3; id < 3 + creatures; id++)
        {
            Assert.True(player.Hand.Remove(id));
            player.Resolve(id);
        }
        player.Mana.Float(new Mana(ManaColor.Black, 1));
        var hand = player.Hand.ToArray();
        var cost = Pips(ManaColor.Black, 6);

        var plan = player.Mana.PlanRituals(cost);
        Assert.Equal(hand, player.Hand);
        Assert.Equal(creatures, player.Board.Count);
        Assert.Equal(1, player.Mana.Available);
        if (creatures == 1)
        {
            Assert.Null(plan);
            return;
        }

        Assert.Equal(new[] { 1, 2 }, plan);
        Assert.True(player.Mana.CastRituals(plan!));
        Assert.Empty(player.Board);
        Assert.True(player.Mana.Pay(cost));
        Assert.Equal(0, player.Mana.Available);
    }

    [Fact]
    public void PlanRituals_SacrificedManaCreature_CannotTapForTheFollowUp()
    {
        var source = Victim with { HasHaste = true, PermanentMana = new Mana(ManaColor.Blue, 1) };
        var player = Player(GoldfishCardRules.Default, Instant(Culling), source);
        Assert.True(player.Hand.Remove(2));
        player.Resolve(2);
        player.Mana.Float(new Mana(ManaColor.Black, 1));

        Assert.Null(player.Mana.PlanRituals(new Cost { Generic = 5 }));
        Assert.Contains(1, player.Hand);
        Assert.False(Assert.Single(player.Board).Tapped);
        Assert.Equal(2, player.Mana.Available);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Pay_AnimatedLotusPetal_CannotSacrificeItTwice(bool planning)
    {
        var player = Player(GoldfishCardRules.Default, Instant(Culling), ReadyPetal());
        Assert.True(player.Hand.Remove(2));
        player.Resolve(2);
        var petal = Assert.Single(player.Board);
        petal.AnimatedBasePower = 1;
        Assert.True(player.Mana.Pay(Pips(ManaColor.Black, 1), spend: false));

        if (planning)
        {
            Assert.Null(player.Mana.PlanRituals(Pips(ManaColor.Black, 4)));
        }
        else
        {
            Assert.False(player.Mana.CastRituals([1]));
        }
        Assert.Contains(1, player.Hand);
        Assert.Same(petal, Assert.Single(player.Board));
        Assert.False(petal.Tapped);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PlanRituals_PriorManaPayment_OnlyTappedCreatureCanStillBeSacrificed(bool sacrifices)
    {
        var source = sacrifices ? ReadyPetal() : Victim with { HasHaste = true, PermanentMana = new Mana(ManaColor.Black, 1) };
        var player = Player(GoldfishCardRules.Default, Instant(Cabal, 2), Instant(Culling), source);
        Assert.True(player.Hand.Remove(3));
        player.Resolve(3);
        Assert.Single(player.Board).AnimatedBasePower = 1;
        player.Mana.Float(new Mana(ManaColor.Black, 1));

        var target = Pips(ManaColor.Black, 6);
        var plan = player.Mana.PlanRituals(target);
        Assert.False(Assert.Single(player.Board).Tapped);
        if (sacrifices)
        {
            Assert.Null(plan);
            return;
        }
        Assert.Equal(new[] { 1, 2 }, plan);
        Assert.True(player.Mana.CastRituals(plan!));
        Assert.True(player.Mana.Pay(target));
    }

    [Fact]
    public void CastRituals_LocalOffering_CanTapAndThenSacrificeSameCreature()
    {
        const string name = "Red offering";
        var rules = Local(name, """{"color":"red","amount":3,"additionalCost":"sacrificeCreature"}""");
        var source = Victim with { HasHaste = true, PermanentMana = new Mana(ManaColor.Black, 1) };
        var player = Player(rules, Instant(name), source);
        Assert.True(player.Hand.Remove(2));
        player.Resolve(2);
        var target = Pips(ManaColor.Red, 3);
        var plan = player.Mana.PlanRituals(target);
        Assert.Equal(new[] { 1 }, plan);
        Assert.True(player.Mana.CastRituals(plan!));
        Assert.Empty(player.Board);
        Assert.True(player.Mana.Pay(target));
    }

    [Theory]
    [InlineData(true, 2)]
    [InlineData(false, 2)]
    [InlineData(true, 3)]
    [InlineData(false, 3)]
    public void PlanRituals_AnimatedLandAndLandGrant_CountsEachSacrificeOnce(bool grantFirst, int lands)
    {
        var player = Player(GoldfishCardRules.Default, Instant(grantFirst ? Rain : Culling),
            Instant(grantFirst ? Culling : Rain), Land with { Name = "Mutavault" }, Land, Land);
        for (int id = 3; id < 3 + lands; id++)
        {
            Assert.True(player.Hand.Remove(id));
            player.EnterLand(id, forceTapped: true);
        }
        player.Board[0].AnimatedBasePower = 2;
        player.Mana.Float(new Mana(ManaColor.Black, 1));
        var target = Pips(ManaColor.Black, 5);

        var plan = player.Mana.PlanRituals(target);
        Assert.Equal(lands, player.Board.Count);
        Assert.Equal(1, player.Mana.Available);
        if (lands == 2)
        {
            Assert.Null(plan);
            return;
        }
        Assert.Equal(new[] { 1, 2 }, plan);
        Assert.True(player.Mana.CastRituals(plan!));
        Assert.True(player.Mana.Pay(target));
        Assert.Empty(player.Board);
    }

    [Fact]
    public void PlanRituals_AnimatedPetalAndSecondCreature_CanSacrificeBoth()
    {
        var player = Player(GoldfishCardRules.Default, Instant(Culling), ReadyPetal(), Victim);
        for (int id = 2; id <= 3; id++)
        {
            Assert.True(player.Hand.Remove(id));
            player.Resolve(id);
        }
        player.Board[0].AnimatedBasePower = 1;
        var target = Pips(ManaColor.Black, 4);
        var plan = player.Mana.PlanRituals(target);
        Assert.Equal(new[] { 1 }, plan);
        Assert.True(player.Mana.CastRituals(plan!));
        Assert.Empty(player.Board);
        Assert.True(player.Mana.Pay(target));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void PlanRituals_AnimatedTreasure_ReservesOneCreatureForSacrifice(int tokens)
    {
        var animator = Spell("Animate", 0) with { Effects = [new Effect(EffectKind.AnimateArtifacts, Trigger.Resolution, 1)] };
        var player = Player(GoldfishCardRules.Default, Instant(Culling), animator);
        for (int i = 0; i < tokens; i++)
        {
            player.Board.Add(new GoldfishPlayer.Permanent(Blank with { Types = CardType.Artifact, HasHaste = true },
                -1, 0, false, false, 0)
            {
                ResourceToken = GoldfishTokenType.Treasure,
                AnimatedBasePower = 1,
            });
        }
        var target = Pips(ManaColor.Black, 4);
        var plan = player.Mana.PlanRituals(target);
        if (tokens == 1)
        {
            Assert.Null(plan);
            Assert.False(player.Mana.CastRituals([1]));
            Assert.Equal(1, player.Mana.Treasure);
            return;
        }
        Assert.Equal(new[] { 1 }, plan);
        Assert.True(player.Mana.CastRituals(plan!));
        Assert.Empty(player.Board);
        Assert.True(player.Mana.Pay(target));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PlanRituals_JaheiraTapsAnimatedTreasureBeforeSacrifice_ChargesTreasureOnce(bool priorRitual)
    {
        const string name = "Green offering";
        var rules = Local(name, """{"color":"red","amount":3,"additionalCost":"sacrificeCreature"}""");
        var green = Pips(ManaColor.Green, 1);
        var offering = Instant(name) with { CastingCost = green };
        var setup = Instant("Green spark") with { CastingCost = green, RitualMana = new Mana(ManaColor.Green, 1) };
        var deck = Deck([GoldfishJaheiraTests.Jaheira], priorRitual ? [setup, offering] : [offering]) with { CardRules = rules };
        var script = new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true };
        var player = new GoldfishGame(deck, null, 1, 0, new GoldfishStatistics(), script).Player!;
        player.Open();
        player.Resolve(0);
        var commander = Assert.Single(player.Board);
        var token = new GoldfishPlayer.Permanent(Blank with { Types = CardType.Artifact, HasHaste = true }, -1, 0, false, false, 0)
        {
            ResourceToken = GoldfishTokenType.Treasure,
            AnimatedBasePower = 1,
        };
        player.Board.Add(token);
        Assert.Same(token, player.RitualSacrifice());
        Assert.Equal(1, player.Mana.Treasure);

        var target = Pips(ManaColor.Red, 3);
        var plan = player.Mana.PlanRituals(target);
        Assert.False(token.Tapped);
        Assert.Equal(1, player.Mana.Treasure);
        Assert.Equal(priorRitual ? new[] { 1, 2 } : new[] { 1 }, plan);
        Assert.True(player.Mana.CastRituals(plan!));
        Assert.True(token.Tapped);
        Assert.Same(commander, Assert.Single(player.Board));
        Assert.Equal(0, player.Mana.Treasure);
        Assert.True(player.Mana.Pay(target));
        Assert.Equal(0, player.Mana.Available);
    }

    private static GoldfishCard ReadyPetal() => Assert.Single(GoldfishCardProfilerTests.Profile(
        Card("Lotus Petal", "Artifact", "{T}, Sacrifice this artifact: Add one mana of any color.", "{0}")).Library,
        card => card.Name == "Lotus Petal") with
    {
        HasHaste = true,
    };

    [Fact]
    public void PlanRituals_TwoLandGrants_CountsEachTappedLandOnce()
    {
        const string name = "Second land grant";
        var rules = Local(name, """{"color":"red","untilEndOfTurn":"sacrificeLand"}""");
        var player = Player(rules, Instant(Rain), Instant(name), Land, Land, Land);
        for (int id = 3; id <= 5; id++)
        {
            Assert.True(player.Hand.Remove(id));
            player.EnterLand(id, forceTapped: true);
        }
        player.Mana.Float(new Mana(ManaColor.Black, 1));
        var hand = player.Hand.ToArray();

        Assert.Null(player.Mana.PlanRituals(new Cost { Generic = 4 }));
        Assert.Equal(hand, player.Hand);
        Assert.Equal(3, player.Board.Count);
        Assert.Equal(1, player.Mana.Available);
        var target = Pips(ManaColor.Black, 3);
        var plan = player.Mana.PlanRituals(target);
        Assert.Equal(new[] { 1 }, plan);
        Assert.True(player.Mana.CastRituals(plan!));
        Assert.True(player.Mana.Pay(target));
        Assert.Empty(player.Board);
    }

    private static GoldfishCardRules Local(string name, string ritual) => LocalRules($$"""
        { "card":"{{name}}", "note":"Local ritual.", "ritual":{{ritual}} }
        """);

    private static GoldfishCard Printed(string name, GoldfishCardRules rules)
    {
        string text = name switch
        {
            Cabal => "Add {B}{B}{B}.\nThreshold — Add {B}{B}{B}{B}{B} instead if seven or more cards are in your graveyard.",
            Songs => "Add {B} for each creature card in your graveyard.",
            Culling => "As an additional cost to cast this spell, sacrifice a creature.\nAdd {B}{B}{B}{B}.",
            Rain => "Until end of turn, lands you control gain \"Sacrifice this land: Add {B}.\"",
            _ => throw new ArgumentOutOfRangeException(nameof(name)),
        };
        var source = Card(name, "Instant", text, name == Cabal ? "{1}{B}" : "{B}", name == Cabal ? 2 : 1);
        var deck = GoldfishCardProfiler.Profile([
            new DeckCardEntry { Card = Card("Captain", "Legendary Creature", ""), Quantity = 1, IsCommander = true },
            new DeckCardEntry { Card = source, Quantity = 1 },
            new DeckCardEntry { Card = Card("Filler", "Artifact", ""), Quantity = 59 },
        ], cardRules: rules);
        return Assert.Single(deck.Library, card => card.Name == name);
    }

    private static GoldfishCard Instant(string name, int value = 1) => Spell(name, value) with
    {
        Types = CardType.Instant,
        CastingCost = new Cost { Generic = value - 1, Symbols = [new Symbol(ManaColor.Black)] },
    };

    private static GoldfishPlayer Player(GoldfishCardRules rules, params GoldfishCard[] cards)
    {
        var deck = Deck([Blank], cards) with { CardRules = rules };
        var script = new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true };
        var player = new GoldfishGame(deck, null, 1, 0, new GoldfishStatistics(), script).Player!;
        player.Open();
        return player;
    }

    private static void CastPaid(GoldfishPlayer player, GoldfishCard ritual, int mana)
    {
        player.Mana.Float(new Mana(ManaColor.Black, mana));
        Assert.True(player.Mana.Pay(ritual.CastingCost));
        Assert.True(player.Cast(1));
    }

    private static void AssertOutput(GoldfishPlayer player, ManaColor color, int amount)
    {
        Assert.Equal(amount, player.Mana.Available);
        if (amount > 0)
        {
            Assert.True(player.Mana.Pay(Pips(color, amount)));
            Assert.Equal(0, player.Mana.Available);
        }
    }

    private static Cost Pips(ManaColor color, int count) =>
        new() { Symbols = Enumerable.Repeat(new Symbol(color), count).ToArray() };
}
