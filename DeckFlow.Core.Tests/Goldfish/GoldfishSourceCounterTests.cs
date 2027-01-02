using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Manabase;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Exercises source counters through real casts in a four-player game.</summary>
public sealed class GoldfishSourceCounterTests
{
    private const string DataText = "Whenever a player casts a noncreature spell, put a +1/+1 counter on Lieutenant Commander Data.\n"
        + "{1}, Remove three counters from among creatures you control: Draw a card.";
    private const string CraftText = "Station\n3+ | Whenever you cast an artifact spell, draw a card. Put a charge counter on this Spacecraft."
        + "\n12+ | Flying\nThis Spacecraft gets +1/+0 for each artifact you control.";
    private const string RalText = "Whenever you cast a noncreature spell, put a loyalty counter on Ral.";

    private static readonly GoldfishCard Instant = Spell("Test instant", 0) with { Types = CardType.Instant };
    private static readonly GoldfishCard Relic = Spell("Relic", 0) with { Types = CardType.Artifact, IsPermanent = true };

    [Theory]
    [InlineData(null, 0, 2)]
    [InlineData("you", 0, 2)]
    [InlineData("opponent", 2, 2)]
    [InlineData("any", 2, 4)]
    public void Cast_LocalPowerRule_FiltersCastersAndIgnoresCreatures(string? controller, int afterOpponent, int afterBoth)
    {
        const string line = "Whenever a player casts a noncreature spell, reinforce the scout.";
        string field = controller is null ? "" : $"\"controller\":\"{controller}\",";
        var rules = LocalRules($$"""
            {"card":"Scout","note":"Grow on qualifying spells.","rules":[{"line":"{{line}}","when":"castSpell",
              {{field}}"spell":{"noncreature":true},"do":[{"action":"addSourceCounters","counter":"power","count":2}]}]}
            """);
        var scout = Read("Scout", "Creature", line, rules);
        var (owner, rival) = Open([scout, Instant, Spell("Bear", 0) with
        {
            Types = CardType.Creature | CardType.Artifact,
            IsCreature = true,
            IsPermanent = true,
            Power = 4,
        }]);
        Deploy(owner, 1);
        var source = Assert.Single(owner.Board);

        Assert.True(rival.Cast(1));
        Assert.Equal(afterOpponent, source.PowerCounters);
        Assert.True(owner.Cast(2));
        Assert.Equal(afterBoth, source.PowerCounters);
        Assert.True(owner.Cast(3));
        Assert.Equal(afterBoth, source.PowerCounters);
    }

    [Fact]
    public void Cast_PrintedDataAndRal_OnlyDataCountsOpponentsAndNeitherCountsCopies()
    {
        var data = Read("Lieutenant Commander Data", "Legendary Artifact Creature — Android Officer", DataText);
        var ral = Read("Ral, Crackling Wit", "Legendary Planeswalker — Ral", RalText);
        Assert.Single(data.Rules);
        Assert.Single(ral.Rules);
        var cantrip = Instant with { Effects = [new Effect(EffectKind.Draw, Trigger.Resolution, 1)] };
        var (owner, rival) = Open([data, ral, Instant with { Name = "Galvanic Iteration" }, cantrip]);
        Deploy(owner, 1);
        Deploy(owner, 2);
        int loyalty = owner.Board[1].LoyaltyCounters;

        Assert.True(rival.Cast(1));
        Assert.Equal(1, owner.Board[0].PowerCounters);
        Assert.Equal(loyalty, owner.Board[1].LoyaltyCounters);
        int hand = owner.Hand.Count;
        Assert.True(owner.Cast(3));
        Assert.True(owner.Cast(4));
        Assert.Equal(hand, owner.Hand.Count); // Two casts, two draws from the cantrip and its copy.
        Assert.Equal(3, owner.Board[0].PowerCounters);
        Assert.Equal(loyalty + 2, owner.Board[1].LoyaltyCounters);
    }

    [Fact]
    public void Cast_DisabledRal_NoncreatureSpellAddsNoLoyalty()
    {
        var rules = LocalRules("""{"card":"Ral, Crackling Wit","enabled":false}""");
        var ral = Read("Ral, Crackling Wit", "Legendary Planeswalker — Ral", RalText, rules);
        var (owner, _) = Open([ral, Instant]);
        Deploy(owner, 1);
        var source = Assert.Single(owner.Board);
        int loyalty = source.LoyaltyCounters;

        Assert.True(owner.Cast(2));

        Assert.Equal(loyalty, source.LoyaltyCounters);
    }

    [Fact]
    public void Cast_DisabledData_RemovesTriggerAndCounterSpending()
    {
        var rules = LocalRules("""{"card":"Lieutenant Commander Data","enabled":false}""");
        var data = Read("Lieutenant Commander Data", "Legendary Artifact Creature — Android Officer", DataText, rules);
        Assert.Empty(data.Rules);
        var (owner, rival) = Open([data, Instant]);
        Deploy(owner, 1);
        var source = Assert.Single(owner.Board);

        Assert.True(rival.Cast(1));
        Assert.True(owner.Cast(2));
        Assert.Equal(0, source.PowerCounters);
        GoldfishEffects.AddPowerCounters(owner, source, 3);
        owner.Mana.Float(new Mana(GoldfishCard.ManaColor.Blue, 1));
        int hand = owner.Hand.Count;
        owner.Policy.Activate();
        Assert.Equal(3, source.PowerCounters);
        Assert.Equal(hand, owner.Hand.Count);
        Assert.Equal(1, owner.Mana.Available);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_PrintedResearchCraft_OnlyDrawsThenChargesOnEligibleOwnCast(bool disabled)
    {
        var rules = disabled ? LocalRules("""{"card":"Uthros Research Craft","enabled":false}""") : GoldfishCardRules.Default;
        var craft = Read("Uthros Research Craft", "Artifact — Spacecraft", CraftText, rules);
        if (disabled)
        {
            Assert.Empty(craft.Rules);
        }
        else
        {
            Assert.Equal(3, Assert.Single(craft.Rules, rule => rule.When == GoldfishRuleEvent.CastSpell).MinimumCharge);
        }

        // Drawing first keeps this listener inactive during the first qualifying cast.
        craft = craft with { Effects = [new Effect(EffectKind.LifeGain, Trigger.CardDrawn, 1) { MinimumCharge = 4 }] };
        var (owner, _) = Open([craft, Relic, Instant, Relic, Relic]);
        Deploy(owner, 1);
        var source = Assert.Single(owner.Board);
        source.Charge = 2;
        Assert.True(owner.Cast(2));
        Assert.Equal(2, source.Charge);
        Assert.Equal(5, owner.Hand.Count);
        source.Charge = 3;
        Assert.True(owner.Cast(3));
        Assert.Equal(3, source.Charge);
        Assert.Equal(4, owner.Hand.Count);
        Assert.True(owner.Cast(4));
        Assert.Equal(disabled ? 3 : 4, source.Charge);
        Assert.Equal(disabled ? 3 : 4, owner.Hand.Count);
        Assert.Equal(40, owner.Driver.Life);
        Assert.True(owner.Cast(5));
        Assert.Equal(disabled ? 3 : 5, source.Charge);
        Assert.Equal(disabled ? 2 : 4, owner.Hand.Count);
        Assert.Equal(disabled ? 40 : 41, owner.Driver.Life);
    }

    [Fact]
    public void Load_OverrideKeepsOnlyCastTrigger_RequiresBundledLoyaltyLines()
    {
        var error = Assert.Throws<InvalidDataException>(() => LocalRules($$"""
            {"card":"Ral, Crackling Wit","note":"Only the cast trigger.","rules":[
              {"line":"{{RalText}}","when":"castSpell","spell":{"types":["artifact"]},
               "do":[{"action":"addSourceCounters","counter":"loyalty","count":1}]}]}
            """));
        Assert.Contains("loyalty", error.Message);
    }

    [Theory]
    [InlineData("Ral, Visiting Mage", "Legendary Planeswalker — Ral", "+1: Create a 1/1 blue and red Otter creature token with prowess.")]
    [InlineData("Ral, Visiting Mage", "Legendary Planeswalker — Ral", "-3: Draw three cards, then discard two cards.")]
    [InlineData("Ral, Visiting Mage", "Legendary Planeswalker — Ral", "-X: Draw X cards.")]
    [InlineData("Ral, Visiting Mage", "Legendary Planeswalker — Ral", "−X: Draw X cards.")]
    public void Profile_LocalOverrideClaimingLoyaltyActivation_RejectsLine(string name, string type, string activation)
    {
        const string trigger = RalText;
        var rules = LocalRules($$"""
            {"card":"{{name}}","note":"Cannot claim a loyalty action.","rules":[
              {"line":"{{trigger}}","when":"enters","do":[{"action":"draw","count":1,"choice":"required"}]},
              {"line":"{{activation}}","when":"enters","do":[{"action":"draw","count":1,"choice":"required"}]}]}
            """);

        var error = Assert.Throws<InvalidDataException>(() => Read(name, type, $"{trigger}\n{activation}", rules));
        Assert.Contains("rules[1].line", error.Message);
        Assert.Contains("loyalty", error.Message);
    }

    [Fact]
    public void Cast_LocalArtifactRule_EachSourceAddsItsOwnCharge()
    {
        const string line = "Whenever you cast an artifact spell, energize this relic.";
        var rules = LocalRules($$"""
            {"card":"Collector","note":"Two charge per artifact spell.","rules":[{"line":"{{line}}","when":"castSpell",
              "spell":{"types":["artifact"]},"do":[{"action":"addSourceCounters","counter":"charge","count":2}]}]}
            """);
        var source = Read("Collector", "Artifact", line, rules);
        var (owner, _) = Open([source, source, Instant, Relic]);
        Deploy(owner, 1);
        Deploy(owner, 2);
        Assert.True(owner.Cast(3));
        Assert.All(owner.Board, permanent => Assert.Equal(0, permanent.Charge));
        Assert.True(owner.Cast(4));
        Assert.Equal(2, owner.Board[0].Charge);
        Assert.Equal(2, owner.Board[1].Charge);
        Assert.Equal(0, owner.Board[2].Charge);
    }

    [Fact]
    public void Cast_DrawThenGrow_SourceCountersResolveBeforeStrongestSelection()
    {
        const string line = "Whenever you cast a noncreature spell, consult the stars.";
        var rules = LocalRules($$"""
            {"card":"Scout","note":"Draw and grow.","rules":[{"line":"{{line}}","when":"castSpell",
              "spell":{"noncreature":true},"do":[{"action":"draw","count":1,"choice":"required"},
              {"action":"addSourceCounters","counter":"power","count":2}]}]}
            """);
        var selector = SpockCardModelTests.Rutherford with { Power = 2 };
        var scout = Read("Scout", "Creature", line, rules) with { Power = 1 };
        var (owner, _) = Open([selector, scout, Relic with { Types = CardType.Spacecraft | CardType.Artifact }]);
        Deploy(owner, 1);
        Deploy(owner, 2);
        int hand = owner.Hand.Count;
        Assert.True(owner.Cast(3));
        Assert.Equal(hand, owner.Hand.Count);
        Assert.Equal(0, owner.Board[0].PowerCounters);
        Assert.Equal(3, owner.Board[1].PowerCounters);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 2)]
    public void Cast_LoyaltyAndGauntlet_RespectBattlefieldOrder(bool gauntletFirst, int loyalty)
    {
        var gauntlet = GoldfishMagecraftEngineTests.ReadGauntlet();
        var ral = Read("Ral, Crackling Wit", "Legendary Planeswalker — Ral", RalText);
        var (owner, _) = Open([gauntlet, ral, Instant]);
        Deploy(owner, gauntletFirst ? 1 : 2);
        Deploy(owner, gauntletFirst ? 2 : 1);
        var walker = owner.Board.Single(p => p.Card.Name == ral.Name);
        walker.LoyaltyCounters = 0;
        Assert.True(owner.Cast(3));
        Assert.Equal(loyalty, walker.LoyaltyCounters);
    }

    [Fact]
    public void Profile_StationTierWithRecognizedBody_RejectsSecondOwner()
    {
        const string line = "3+ | Flying. Whenever you cast an artifact spell, consult the stars.";
        var rules = LocalRules($$"""
            {"card":"Test Craft","note":"Cannot claim flying.","rules":[{"line":"{{line}}","when":"castSpell",
              "spell":{"types":["artifact"]},"do":[{"action":"addSourceCounters","counter":"charge","count":1}]}]}
            """);
        var error = Assert.Throws<InvalidDataException>(() => Read("Test Craft", "Artifact — Spacecraft", line, rules));
        Assert.Contains("not wholly unread", error.Message);
    }

    private static GoldfishCardRules LocalRules(string json)
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            File.WriteAllText(Path.Combine(folder.FullName, "source.json"), json);
            return GoldfishCardRules.Load(folder.FullName);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private static GoldfishCard Read(string name, string type, string text, GoldfishCardRules? rules = null)
    {
        var source = Card(name, type, text, "{R}", 1) with
        {
            Power = "2",
            Toughness = "2",
            Loyalty = type.Contains("Planeswalker") ? "4" : null,
        };
        var deck = GoldfishCardProfiler.Profile([
            new DeckCardEntry { Card = Card("Captain", "Legendary Creature", ""), Quantity = 1, IsCommander = true },
            new DeckCardEntry { Card = source, Quantity = 1 },
            new DeckCardEntry { Card = Card("Filler", "Artifact", ""), Quantity = 59 },
        ], cardRules: rules);
        return deck.Library.Single(card => card.Name == name);
    }

    private static (GoldfishPlayer Owner, GoldfishPlayer Rival) Open(GoldfishCard[] cards)
    {
        var decks = Create();
        decks[2] = Deck([Blank], cards);
        decks[0] = Deck([Blank], [Instant]);
        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1], new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        var owner = game.Seats[2].Player;
        var rival = game.Seats[0].Player;
        owner.Open();
        rival.Open();
        return (owner, rival);
    }

    private static void Deploy(GoldfishPlayer player, int id)
    {
        Assert.True(player.Hand.Remove(id));
        player.Resolve(id);
    }
}
