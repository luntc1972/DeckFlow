using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishClauseTests
{
    private const string Prologue = "Prologue to Phyresis";
    private const string Poison = "Each opponent gets a poison counter.";
    private const string Cobra = "Lotus Cobra";
    private const string Mana = "add one mana of any color.";
    private const string Landfall = "Landfall — Whenever a land you control enters, ";
    private const string Provisioner = "Tireless Provisioner";
    private const string Choice = "create a Food token or a Treasure token.";
    private const string Samwise = "Samwise Gamgee";
    private const string Cook = "Whenever another nontoken creature you control enters, create a Food token.";
    private const string Spelunking = "Spelunking";
    private const string Untapped = "Lands you control enter untapped.";
    private const string Tekuthal = "Tekuthal, Inquiry Dominus";
    private const string Twice = "If you would proliferate, proliferate twice instead.";
    private const string Local = "Local Multiplier";
    private const string ThreeTimes = "If you would proliferate, proliferate three times instead.";
    private const string LocalRule = """
        {
          "card": "Local Multiplier",
          "note": "Repeat proliferating.",
          "clause": {
            "text": "If you would proliferate, proliferate three times instead",
            "when": "resolution",
            "action": "repeatProliferate",
            "count": 3
          }
        }
        """;

    [Theory]
    [InlineData(Spelunking, "Enchantment", Untapped, EffectKind.UntappedLands, Trigger.Continuous)]
    [InlineData(Prologue, "Instant", Poison, EffectKind.PoisonEachOpponent, Trigger.Resolution)]
    [InlineData(Tekuthal, "Legendary Creature", Twice, EffectKind.DoubleProliferate, Trigger.Continuous)]
    [InlineData(Cobra, "Creature", Landfall + Mana, EffectKind.ColoredMana, Trigger.Landfall)]
    [InlineData(Samwise, "Legendary Creature", Cook, EffectKind.Food, Trigger.OtherNontokenCreatureEnters)]
    [InlineData(Provisioner, "Creature", Landfall + Choice, EffectKind.Treasure, Trigger.Landfall)]
    public void Profile_BundledClause_ExactOnceAndDisabledOnlyForNamedCard(string name, string type, string oracle,
        EffectKind kind, Trigger timing)
    {
        var enabled = Read(name, type, oracle);
        var expected = Assert.Single(enabled.Effects);
        Assert.Equal(kind, expected.Kind);
        Assert.Equal(timing, expected.Trigger);
        Assert.Equal(0, Assert.Single(enabled.EffectLineIndexes));
        Assert.Equal(GoldfishCardStatus.Full, enabled.ReadingStatus);

        var rules = Disabled(name);
        var disabled = Read(name, type, oracle, rules);
        Assert.Empty(disabled.Effects);
        Assert.Empty(disabled.EffectLineIndexes);
        Assert.True(Assert.Single(disabled.Lines).NeedsReading);

        var other = Read("A Different Card", type, oracle, rules);
        Assert.Equal(expected, Assert.Single(other.Effects));
        Assert.Equal(0, Assert.Single(other.EffectLineIndexes));
        Assert.Equal(GoldfishCardStatus.Full, other.ReadingStatus);
    }

    [Theory]
    [InlineData(Prologue, false, 1)]
    [InlineData(Prologue, true, 0)]
    [InlineData("Unrelated Cantrip", true, 1)]
    public void Resolve_DisabledPrologue_LeavesDrawAndOtherCardsIntact(string name, bool disable, int poison)
    {
        var rules = disable ? Disabled(Prologue) : GoldfishCardRules.Default;
        var card = Read(name, "Instant", Poison + "\nDraw a card.", rules);
        Assert.Equal(poison, card.Effects.Count(effect => effect.Kind == EffectKind.PoisonEachOpponent));
        Assert.Single(card.Effects, effect => effect.Kind == EffectKind.Draw);
        Assert.Equal(1, card.EffectLineIndexes[^1]);
        Assert.False(card.Lines[1].NeedsReading);
        Assert.Equal(poison == 0, card.Lines[0].NeedsReading);

        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [card]) with { CardRules = rules };
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3], Script());
        bool resolved = false;
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            resolved = true;
            Assert.True(active.Player.Hand.Remove(1));
            int before = active.Player.Hand.Count;
            active.Player.Resolve(1);
            Assert.Equal(before + 1, active.Player.Hand.Count);
            Assert.Equal(0, active.Poison);
            Assert.All(game.Seats.Where(seat => seat != active), seat => Assert.Equal(poison, seat.Poison));
        });
        Assert.True(resolved);
    }

    [Theory]
    [InlineData(Mana, EffectKind.ColoredMana)]
    [InlineData(Choice, EffectKind.Treasure)]
    [InlineData("If you would proliferate, proliferate twice instead.", EffectKind.DoubleProliferate)]
    [InlineData(Untapped, EffectKind.UntappedLands)]
    public void Profile_SharedClauseAtWrongTime_DoesNotMatch(string text, EffectKind kind)
    {
        string line = kind is EffectKind.UntappedLands or EffectKind.DoubleProliferate ? Landfall + text : text;
        var card = Read("Different Timing", "Enchantment", line);
        Assert.DoesNotContain(card.Effects, effect => effect.Kind == kind);
    }

    [Fact]
    public void Profile_SharedAnyTiming_UsesOriginalLandfallTrigger()
    {
        var card = Read("Poison Garden", "Enchantment", Landfall + Poison.ToLowerInvariant());
        var effect = Assert.Single(card.Effects);
        Assert.Equal(EffectKind.PoisonEachOpponent, effect.Kind);
        Assert.Equal(Trigger.Landfall, effect.Trigger);
        Assert.Equal(1, effect.Amount);
    }

    [Theory]
    [InlineData(Cobra, Mana, 1, 0)]
    [InlineData(Provisioner, Choice, 0, 1)]
    public void Fire_Landfall_CreatesOnlyTheSelectedResource(string name, string text, int floating, int treasure)
    {
        var card = Read(name, "Creature", Landfall + text, GoldfishCardRules.Default);
        var player = Player(card, GoldfishCardRules.Default);
        player.Fire(Trigger.Landfall);
        Assert.Equal(treasure, player.TokenCount(GoldfishTokenType.Treasure));
        Assert.Equal(0, player.TokenCount(GoldfishTokenType.Food));
        Assert.Equal(floating + treasure, player.Mana.Available);
        player.Mana.ClearFloating();
        Assert.Equal(treasure, player.Mana.Available);
    }

    [Theory]
    [InlineData(Tekuthal, Twice, false, 2)]
    [InlineData(Tekuthal, Twice, true, 1)]
    [InlineData(Local, ThreeTimes, false, 3)]
    [InlineData(Local, ThreeTimes, true, 1)]
    public void Proliferate_NamedReplacement_MultipliesOnlyWhenEnabled(string name, string text, bool disable, int count)
    {
        var rules = disable ? Disabled(name) : name == Local ? LocalRules(LocalRule) : GoldfishCardRules.Default;
        var card = Read(name, "Legendary Creature", text.ToUpperInvariant(), rules);
        var player = Player(card, rules);
        var body = Assert.Single(player.Board);
        body.PowerCounters = 1;
        player.Proliferate();
        Assert.Equal(1 + count, body.PowerCounters);
    }

    [Fact]
    public void Profile_LocalClause_DoesNotRegisterSharedWordingOrChangeBundledCard()
    {
        var rules = LocalRules(LocalRule);
        var local = Read(Local, "Creature", ThreeTimes, rules);
        Assert.Equal(GoldfishCardStatus.Full, local.ReadingStatus);
        Assert.Single(local.Effects);

        var other = Read("Unrelated Multiplier", "Creature", ThreeTimes, rules);
        Assert.DoesNotContain(other.Effects, effect => effect.Kind == EffectKind.DoubleProliferate);
        var shipped = Read(Tekuthal, "Legendary Creature", Twice, rules);
        Assert.Equal(Assert.Single(Read(Tekuthal, "Legendary Creature", Twice).Effects), Assert.Single(shipped.Effects));
    }

    [Theory]
    [InlineData(Twice)]
    [InlineData("If you would proliferate, proliferate three times instead and draw a card.")]
    [InlineData(Landfall + ThreeTimes)]
    public void Profile_LocalClauseWrongTextOrTiming_RejectsInsteadOfFallingBack(string oracle)
    {
        var rules = LocalRules(LocalRule);
        Assert.Throws<InvalidDataException>(() => Read(Local, "Creature", oracle, rules));
    }

    [Theory]
    [InlineData("\"count\": 3", "\"count\": 1")]
    [InlineData("\"count\": 3", "\"count\": 11")]
    [InlineData("\"count\": 3", "\"count\": 3, \"share\": true")]
    [InlineData("instead\"", "instead.\"")]
    [InlineData("resolution", "unknown")]
    [InlineData("repeatProliferate", "unknown")]
    public void Load_InvalidLocalClause_RejectsDefinition(string before, string after)
    {
        Assert.Throws<InvalidDataException>(() => LocalRules(LocalRule.Replace(before, after)));
    }

    [Fact]
    public void Profile_LocalFoodOverride_BindsEntryWithoutTakingHistoricActivation()
    {
        const string recovery = "Sacrifice three Foods: Return target historic card from your graveyard to your hand.";
        var rules = LocalRules("""
            {"card":"Samwise Gamgee","note":"Food for entrants.",
             "clause":{"text":"create a Food token","when":"otherNontokenCreatureEnters",
                       "action":"createToken","token":"food","count":1}}
            """);
        var card = Read(Samwise, "Legendary Creature", Cook + "\n" + recovery, rules);
        Assert.Single(card.Effects, effect => effect.Kind == EffectKind.Food);
        Assert.True(GoldfishRuleOwnership.OwnsNativeLine(card, recovery));
    }

    [Fact]
    public void Profile_LocalClauseUnderNativeActivation_RejectsReservedLine()
    {
        var rules = LocalRules("""
            {"card":"Captain Sisay","note":"Reserved.",
             "clause":{"text":"each opponent gets two poison counters","when":"any",
                       "action":"poisonOpponents","count":2}}
            """);
        Assert.Throws<InvalidDataException>(() => Read("Captain Sisay", "Legendary Creature",
            "{T}: Each opponent gets two poison counters.", rules));
    }

    [Fact]
    public void Profile_RemovalWithLocalInstruction_UsesSameRulesForBothSentences()
    {
        var rules = LocalRules("""
            {"card":"Venom","note":"Poison.",
             "clause":{"text":"each opponent gets two poison counters","when":"any",
                       "action":"poisonOpponents","count":2}}
            """);
        var card = Read("Venom", "Instant", "Destroy target creature. Each opponent gets two poison counters.", rules);
        Assert.Equal(TableRemoval.Kind.Targeted, card.TableInteraction.Kind);
        Assert.Equal(2, Assert.Single(card.Effects, effect => effect.Kind == EffectKind.PoisonEachOpponent).Amount);
    }

    [Theory]
    [InlineData("food", "Create a Food token.", true)]
    [InlineData("treasure", "Create a Treasure token.", false)]
    public void Profile_LocalResourceAtResolution_BindsOnlyIfUnclaimed(string token, string text, bool allowed)
    {
        var rules = LocalRules($$"""
            {"card":"Stockpile","note":"Create a resource.",
             "clause":{"text":"{{text.TrimEnd('.')}}","when":"resolution",
                       "action":"createToken","token":"{{token}}","count":1} }
            """);
        if (!allowed)
        {
            Assert.Throws<InvalidDataException>(() => Read("Stockpile", "Instant", text, rules));
            return;
        }

        var effect = Assert.Single(Read("Stockpile", "Instant", text, rules).Effects);
        Assert.Equal(Trigger.Resolution, effect.Trigger);
        Assert.Equal(EffectKind.Food, effect.Kind);
    }

    [Fact]
    public void Profile_EntryTrigger_DoesNotGrantContinuousReplacement()
    {
        var card = Read("Visitor", "Creature", "When this creature enters, " + Untapped);
        Assert.DoesNotContain(card.Effects, effect => effect.Kind == EffectKind.UntappedLands);
    }

    private static GoldfishCardRules Disabled(string name) => LocalRules($$"""{"card":"{{name}}","enabled":false}""");

    private static GoldfishCard Read(string name, string type, string oracle, GoldfishCardRules? rules = null)
    {
        var deck = GoldfishCardProfiler.Profile([
            new DeckCardEntry { Card = Card("Captain", "Legendary Creature", ""), Quantity = 1, IsCommander = true },
            new DeckCardEntry { Card = Card(name, type, oracle, "{2}", 2), Quantity = 1 },
            new DeckCardEntry { Card = Card("Filler", "Artifact", ""), Quantity = 59 },
        ], cardRules: rules ?? GoldfishCardRules.Default);
        return Assert.Single(deck.Library, card => card.Name == name);
    }

    private static GoldfishScript Script() => new() { KeepOpeningHand = true, KeepDeckOrder = true };

    private static GoldfishPlayer Player(GoldfishCard card, GoldfishCardRules rules)
    {
        var deck = Deck([Blank], [card]) with { CardRules = rules };
        var player = new GoldfishGame(deck, null, 1, 0, new GoldfishStatistics(), Script()).Player!;
        player.Open();
        Assert.True(player.Hand.Remove(1));
        player.Resolve(1);
        return player;
    }
}
