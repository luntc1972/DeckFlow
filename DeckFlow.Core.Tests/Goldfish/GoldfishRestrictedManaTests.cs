using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Verifies spending restrictions on cards with two competing tap abilities.</summary>
public sealed class GoldfishRestrictedManaTests
{
    private const string Name = "Tablet of Discovery";
    private const string Oracle = "When this artifact enters, mill a card. You may play that card this turn. (To mill a card, put the top card of your library into your graveyard.)\n{T}: Add {R}.\n{T}: Add {R}{R}. Spend this mana only to cast instant and sorcery spells.";
    private const string Local = """
        {"card":"Study Stone","note":"One blue or three only for instants and sorceries.",
         "restrictedMana":{"color":"blue","amount":3,"spells":"instantOrSorcery"}}
        """;

    private static GoldfishCard Read(string oracle = Oracle, GoldfishCardRules? rules = null, string name = Name, string color = "R")
    {
        var source = Card(name, "Artifact", oracle, "{2}{R}", 3) with { ProducedMana = [color] };
        var (_, cards) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = source, Quantity = 1 }],
            rules ?? GoldfishCardRules.Default);
        return Assert.Single(cards);
    }

    private static Cost Pips(ManaColor color, int count) =>
        new() { Symbols = Enumerable.Repeat(new Symbol(color), count).ToArray() };

    private static GoldfishPlayer Player(GoldfishCard card, bool stack = false, GoldfishCardRules? rules = null,
        ManaColor color = ManaColor.Red, GoldfishCard? grant = null)
    {
        var spell = Spell("Spell", 2) with { Types = CardType.Instant, CastingCost = Pips(color, 2) };
        var deck = Deck([Blank], [card, spell, spell with { Types = CardType.Sorcery },
            spell with { Types = CardType.Artifact, IsPermanent = true }, TableAnswerTestDecks.Body("Bear", 2, 2), grant ?? Blank])
            with
        {
            CardRules = rules ?? GoldfishCardRules.Default,
        };
        var script = new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true };
        var player = new GoldfishGame(deck, null, 1, 0, new GoldfishStatistics(), script, useStack: stack).Player!;
        player.Open();
        Assert.True(player.Cast(1, free: true));
        return player;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PlanRituals_RestrictedArtifactCanPayOrdinaryRedForCreature(bool reserve)
    {
        var ritual = Spell("Dark Ritual", 1) with
        {
            Types = CardType.Instant,
            CastingCost = Pips(ManaColor.Black, 1),
            RitualMana = new Mana(ManaColor.Black, 3),
        };
        var swamp = Land with { LandMana = new Mana(ManaColor.Black, 1) };
        var island = Land with { LandMana = new Mana(ManaColor.Blue, 1) };
        var deck = Deck([Blank], [Read(), ritual, swamp, island]);
        var script = new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true };
        var player = new GoldfishGame(deck, null, 1, 0, new GoldfishStatistics(), script).Player!;
        player.Open();
        Assert.True(player.Cast(1, free: true));
        Assert.True(player.Hand.Remove(3));
        player.EnterLand(3);
        if (reserve)
        {
            Assert.True(player.Hand.Remove(4));
            player.EnterLand(4);
        }
        var cost = Pips(ManaColor.Red, 1) with { Generic = 3 };
        var plan = player.Mana.PlanRituals(cost, reserve: reserve ? Pips(ManaColor.Blue, 1) : null);
        Assert.Equal([2], plan);
        Assert.All(player.Board, p => Assert.False(p.Tapped));
    }

    /// <summary>Both schedulers can pay the full cost for either spell type without using the source twice.</summary>
    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 3)]
    [InlineData(true, 3)]
    public void Pay_InstantOrSorcery_OnlyOneTap(bool stack, int id)
    {
        var card = Read();
        var player = Player(card, stack);
        Assert.Single(player.Graveyard);
        Assert.False(player.Mana.Pay(player.CostToPay(id, out _), reserve: new Cost { Generic = 1 }));
        Assert.False(Assert.Single(player.Board).Tapped);
        Assert.True(player.Mana.Pay(player.CostToPay(id, out _)));
        Assert.True(player.Cast(id));
        Assert.True(Assert.Single(player.Board).Tapped);
        Assert.False(player.Mana.Pay(new Cost { Generic = 1 }));
        Assert.Equal(GoldfishCardStatus.Full, card.ReadingStatus);
        Assert.Equal(3, card.Lines.Count);
        Assert.Single(card.Rules);
    }

    /// <summary>A normal activation, artifact or creature spell may only spend the unrestricted mode.</summary>
    [Fact]
    public void Pay_OrdinaryCost_OnlyOneRed()
    {
        var player = Player(Read());
        Assert.False(player.Mana.Pay(player.CostToPay(4, out _)));
        Assert.False(player.Mana.Pay(player.CostToPay(5, out _)));
        Assert.False(player.Mana.Pay(new Cost { Generic = 2 }));
        Assert.False(player.Mana.Pay(Pips(ManaColor.Red, 2)));
        Assert.True(player.Mana.Pay(Pips(ManaColor.Red, 1)));
        Assert.False(player.Mana.Pay(player.CostToPay(2, out _) with { Symbols = [], Generic = 1 }));
    }

    /// <summary>The second red left floating after a smaller spell keeps its spending restriction.</summary>
    [Fact]
    public void Pay_RestrictedRemainder_CannotPayActivationsOrOtherSpells()
    {
        var player = Player(Read());
        var one = player.CostToPay(2, out _) with { Symbols = [new Symbol(ManaColor.Red)] };
        Assert.True(player.Mana.Pay(one));
        Assert.True(Assert.Single(player.Board).Tapped);
        Assert.False(player.Mana.Pay(new Cost { Generic = 1 }));
        Assert.False(player.Mana.Pay(player.CostToPay(4, out _) with { Symbols = [new Symbol(ManaColor.Red)] }));
        Assert.True(player.Mana.Pay(one));
        Assert.False(player.Mana.Pay(one));
    }

    /// <summary>One source cannot pay once in each mode, even across a combined reserve.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Reserve_OneRestrictedOneOrdinary_UsesSeparateSources(bool restrictedFirst)
    {
        var player = Player(Read());
        var spell = player.CostToPay(2, out _) with { Symbols = [], Generic = 1 };
        var activation = new Cost { Generic = 1 };
        var first = restrictedFirst ? spell : activation;
        var second = restrictedFirst ? activation : spell;
        Assert.False(player.Mana.Pay(first, reserve: second));
        Assert.False(Assert.Single(player.Board).Tapped);
        player.Mana.Float(new Mana(ManaColor.Blue, 1));
        Assert.True(player.Mana.Pay(first, reserve: second));
        Assert.True(player.Mana.Pay(second));
    }

    /// <summary>One spell can use either restriction, but the noncreature artifact can only use the broader one.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Reserve_TwoRestrictedSources_MatchesThePayingSpell(bool instantFirst)
    {
        var sources = new[]
        {
            new Mana(ManaColor.Red, 2) { InstantOrSorceryOnly = true },
            new Mana(ManaColor.Red, 1) { NoncreatureSpellOnly = true },
        };
        var instant = Pips(ManaColor.Red, 2) with { InstantOrSorcerySpell = true, NoncreatureSpellSlot = 1 };
        var artifact = new Cost { Generic = 1, NoncreatureSpellSlot = 2 };
        var spent = new int[2];
        Assert.True(ManaPayment.TryPayWithReserve(sources, instantFirst ? instant : artifact,
            instantFirst ? artifact : instant, spent, 10, 0));
        Assert.Equal(instantFirst ? new[] { 2, 0 } : new[] { 0, 1 }, spent);
        var smaller = instant with { Symbols = [new Symbol(ManaColor.Red)] };
        var larger = artifact with { Generic = 2 };
        Assert.False(ManaPayment.TryPayWithReserve(sources, instantFirst ? smaller : larger,
            instantFirst ? larger : smaller, spent, 10, 0));
    }

    /// <summary>A granted artifact tap is an alternative, never extra mana from a tapped permanent.</summary>
    [Fact]
    public void Pay_GrantedAlternative_DoesNotConvertFloatingRedOrTapTwice()
    {
        var grant = Profile(Card("Grant", "Creature", "Tap an untapped artifact you control: Add {U}.", "{1}", 1))
            .Library.First(card => card.Name == "Grant");
        var player = Player(Read(), grant: grant);
        Assert.True(player.Cast(6, free: true));
        Assert.True(player.Mana.Pay(Pips(ManaColor.Blue, 1), spend: false));
        var spell = player.CostToPay(2, out _);
        Assert.False(player.Mana.Pay(spell with { Symbols = [new Symbol(ManaColor.Blue), new Symbol(ManaColor.Red)] }));
        Assert.True(player.Mana.Pay(spell with { Symbols = [new Symbol(ManaColor.Red)] }));
        Assert.False(player.Mana.Pay(Pips(ManaColor.Red, 1)));
        Assert.False(player.Mana.Pay(spell with { Symbols = [new Symbol(ManaColor.Blue)] }));
        Assert.True(player.Mana.Pay(spell with { Symbols = [new Symbol(ManaColor.Red)] }));
    }

    /// <summary>The tabletop and stack schedulers can both spend the restricted tap to cast an instant.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Table_PaidInstant_ConsumesTheSingleSource(bool stack)
    {
        var spell = Spell("Two red", 2) with { Types = CardType.Instant, CastingCost = Pips(ManaColor.Red, 2) };
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [Read(), spell]);
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true },
            stackPilot: stack ? new GoldfishStackPilot { UseCardModels = true } : null);
        bool ran = false;
        game.Run(default, active =>
        {
            if (game.Turn == 1)
            {
                ran = true;
                var player = active.Player;
                Assert.True(player.Cast(1, free: true));
                Assert.True(player.Mana.Pay(player.CostToPay(2, out int tax), tax));
                Assert.True(player.Cast(2));
                Assert.True(Assert.Single(player.Board).Tapped);
                Assert.False(player.Mana.Pay(Pips(ManaColor.Red, 1)));
            }
        });
        Assert.True(ran);
    }

    /// <summary>A disabled or stale option leaves the independent printed tap usable.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Profile_DisabledOrStale_NoUnrestrictedDoubleMana(bool disabled)
    {
        var rules = disabled ? LocalRules("""{"card":"Tablet of Discovery","enabled":false}""") : GoldfishCardRules.Default;
        var card = Read(disabled ? Oracle : Oracle.Replace("instant and sorcery", "creature"), rules);
        Assert.NotEqual(GoldfishCardStatus.Full, card.ReadingStatus);
        var player = Player(card, rules: rules);
        Assert.False(player.Mana.Pay(player.CostToPay(2, out _)));
        Assert.True(player.Mana.Pay(Pips(ManaColor.Red, 1)));
    }

    /// <summary>Another artifact can use the typed rule with a different color and quantity.</summary>
    [Fact]
    public void Profile_LocalRule_RequiresPrintedAmountAndRestriction()
    {
        var rules = LocalRules(Local);
        const string text = "{T}: Add {U}.\n{T}: Add {U}{U}{U}. Spend this mana only to cast instant and sorcery spells.";
        var card = Read(text, rules, "Study Stone", "U");
        Assert.Equal(GoldfishCardStatus.Full, card.ReadingStatus);
        var player = Player(card, rules: rules, color: ManaColor.Blue);
        Assert.False(player.Mana.Pay(new Cost { Generic = 2 }));
        Assert.True(player.Mana.Pay(player.CostToPay(2, out _), tax: 1));
        Assert.Throws<InvalidDataException>(() => Read(text.Replace("{U}{U}{U}", "{U}{U}"), rules, "Study Stone", "U"));
        Assert.Throws<InvalidDataException>(() => LocalRules(Local.Replace("instantOrSorcery", "noncreature")));
    }
}
