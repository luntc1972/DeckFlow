using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Exercises exact printed abilities at the point where Oracle coverage is assigned.</summary>
public sealed class GoldfishPrintedAbilityTests
{
    [Theory]
    [InlineData("Altar of the Brood", "Artifact", 1,
        "Whenever another permanent you control enters, each opponent mills a card.")]
    [InlineData("Bristly Bill, Spine Sower", "Creature", 2,
        "Landfall — Whenever a land you control enters, put a +1/+1 counter on target creature.\n{3}{G}{G}: Double the number of +1/+1 counters on each creature you control.")]
    [InlineData("Extruder", "Artifact Creature", 2,
        "Echo {4}\nSacrifice an artifact: Put a +1/+1 counter on target creature.")]
    [InlineData("Jaheira, Friend of the Forest", "Creature", 1,
        "Tokens you control have \"{T}: Add {G}.\"")]
    [InlineData("Lonis, Genetics Expert", "Creature", 3,
        "Evolve\nWhenever one or more +1/+1 counters are put on Lonis, investigate that many times.\nWhenever you sacrifice a Clue, put a +1/+1 counter on another target creature you control.")]
    [InlineData("Peregrin Took", "Creature", 2,
        "If one or more tokens would be created under your control, those tokens plus an additional Food token are created instead.\nSacrifice three Foods: Draw a card.")]
    public void Profile_PrintedBundle_RequiresEveryLineAndSourceType(string name, string type, int count, string text)
    {
        var card = Read(name, type, text, GoldfishCardRules.Default);
        Assert.Equal(count, card.Effects.Count);
        Assert.Equal(Enumerable.Range(0, count), card.EffectLineIndexes);
        Assert.All(card.Lines, line => Assert.Equal(GoldfishLineStatus.Read, line.Status));

        var disabled = LocalRules($$"""{"card":"{{name}}","enabled":false}""");
        Assert.Empty(Read(name, type, text, disabled).Effects);
        Assert.Empty(Read(name, "Enchantment", text, GoldfishCardRules.Default).Effects);
        Assert.Empty(Read(name, type, text + " changed", GoldfishCardRules.Default).Effects);
    }

    [Fact]
    public void Profile_LocalCounterSource_AppliesProtectionAndOnlyItsDeclaredCost()
    {
        const string source = "Second counter source";
        const string first = "Landfall — Whenever a land you control enters, put a +1/+1 counter on target creature.";
        const string second = "{2}{R}: Double the number of +1/+1 counters on each creature you control.";
        var rules = LocalRules($$"""
            {
              "card":"{{source}}", "note":"Alternate source.",
              "abilities":[
                {"line":"{{first}}", "requires":"creature", "when":"landfall","kind":"targetCreatureCounter","count":1},
                {"line":"{{second}}", "requires":"creature", "when":"activation","kind":"doubleCreatureCounters", "cost":"{2}{R}"}
              ]
            }
            """);
        var card = Read(source, "Creature", first + "\n" + second, rules);
        var cost = Assert.Single(card.Effects, effect => effect.Kind == EffectKind.DoubleCreatureCounters).ActivationCost!;
        Assert.Equal(2, cost.Generic);
        Assert.Equal(ManaColor.Red, Assert.Single(cost.Symbols).Colors);
        var creature = new GoldfishPlayer.Permanent(card, 1, 0, false, false, 1);
        var target = new GoldfishPlayer.Permanent(card with { OracleText = "Shroud" }, 2, 0, false, false, 1);
        Assert.False(GoldfishCounterEngineCards.CanTargetForCounter(creature, target));
        Assert.Throws<InvalidDataException>(() => Read(source, "Creature", first, rules));
    }

    [Fact]
    public void Profile_QuotedGrant_MustMatchWholeLine()
    {
        const string name = "Jaheira, Friend of the Forest";
        const string changed = "Tokens you control have \"{T}: Add {R}.\"";
        var card = Read(name, "Creature", changed, GoldfishCardRules.Default);
        Assert.Empty(card.Effects);
        var prefix = LocalRules("""
            {
              "card":"Fixture", "note":"An incomplete line.",
              "abilities":[{"line":"Tokens you control have","requires":"creature","when":"continuous","kind":"tokenGreenMana"}]
            }
            """);
        Assert.Throws<InvalidDataException>(() => Read("Fixture", "Creature", changed, prefix));
    }

    [Theory]
    [InlineData("""{"line":"Echo {4}","requires":"artifactCreature","when":"turnStart","kind":"echo","cost":"4"}""")]
    [InlineData("""{"line":"Echo {4}","requires":"artifactCreature","when":"turnStart","kind":"echo","cost":"{3}"}""")]
    [InlineData("""{"line":"Echo {G}","requires":"artifactCreature","when":"turnStart","kind":"echo","cost":"{G}"}""")]
    [InlineData("""{"line":"{X}: Double.","requires":"creature","when":"activation","kind":"doubleCreatureCounters","cost":"{X}"}""")]
    [InlineData("""{"line":"{2}: Double.","requires":"creature","when":"activation","kind":"doubleCreatureCounters"}""")]
    [InlineData("""{"line":"Evolve","requires":"instant","when":"otherCreatureEnters","kind":"evolve","count":1}""")]
    [InlineData("""{"line":"Evolve","requires":"artifact","when":"otherCreatureEnters","kind":"evolve","count":1}""")]
    [InlineData("""{"line":"Evolve","requires":"creature","when":"otherCreatureEnters","kind":"evolve","count":1,"cost":"{2}"}""")]
    [InlineData("""{"line":"Evolve","requires":"creature","when":"otherCreatureEnters","kind":"draw"}""")]
    public void Load_UnsupportedAbility_RejectsRule(string item)
    {
        Assert.Throws<InvalidDataException>(() => LocalRules($$"""
            {"card":"Fixture","note":"Bad rule.","abilities":[{{item}}]}
            """));
    }

    [Fact]
    public void Profile_LocalAbilityCannotTakeOverParsedEffect_RejectsSecondOwner()
    {
        const string line = "When this creature enters, draw a card.";
        var rules = LocalRules($$"""
            {"card":"Fixture","note":"Conflict.","abilities":[{"line":"{{line}}","requires":"creature","when":"landfall","kind":"targetCreatureCounter","count":1}]}
            """);
        Assert.Single(Read("Fixture", "Creature", line, GoldfishCardRules.Default).Effects);
        Assert.Throws<InvalidDataException>(() => Read("Fixture", "Creature", line, rules));
    }

    [Fact]
    public void Load_LocalOverrides_RejectPartialOrDuplicateAbilityLines()
    {
        const string item = """{"line":"Echo {4}","requires":"artifactCreature","when":"turnStart","kind":"echo","cost":"{4}"}""";
        Assert.Throws<InvalidDataException>(() => LocalRules($$"""
            {"card":"Extruder","note":"Partial replacement.","abilities":[{{item}}]}
            """));
        Assert.Throws<InvalidDataException>(() => LocalRules($$"""
            {"card":"Fixture","note":"Duplicate ability.","abilities":[{{item}},{{item}}]}
            """));
    }

    [Theory]
    [InlineData(1, 3, 2, 1)]
    [InlineData(2, 3, 2, 3)]
    [InlineData(4, 3, 0, 5)]
    [InlineData(2, 2, 2, 3, true)]
    [InlineData(2, 3, 3, 3, true)]
    [InlineData(2, 2, 2, 3, true, true)]
    [InlineData(2, 3, 3, 3, true, true)]
    public void Activate_LocalFoodCost_OnlyPaysForCompleteDraws(int count, int library, int drawn, int remainingFood,
        bool optional = false, bool stack = false)
    {
        string line = $"Sacrifice two Foods: Draw {count} cards.";
        var rules = LocalRules($$"""
            {"card":"Pantry","note":"Food payment.","abilities":[
                {"line":"{{line}}","requires":"creature","when":"activation","kind":"draw","sacrificeFood":2,"count":{{count}} }
            ]}
            """);
        var source = Read("Pantry", "Creature", line, rules);
        var decks = TableTestDecks.Create();
        var reward = TableTestDecks.Creature("Optional reward", 1, new Effect(EffectKind.Draw, Trigger.TokenSacrificed, 1)
        {
            OptionalDraw = true,
            DrawLifeLoss = 1,
            TokenType = GoldfishTokenType.Food,
        });
        decks[0] = new GoldfishDeck(decks[0].Commanders, [source, reward, .. decks[0].Library.Skip(2)], [], rules);
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3], new GoldfishScript { KeepOpeningHand = true },
            stackPilot: stack ? new GoldfishStackPilot { UseCardModels = true } : null);
        game.Run(default, seat =>
        {
            if (game.Turn == 1)
            {
                var player = seat.Player;
                player.Hand.Remove(1);
                player.Resolve(1);
                if (optional)
                {
                    player.Hand.Remove(2);
                    player.Resolve(2);
                }
                player.MakeTokens(GoldfishTokenType.Food, 5);
                player.Draw(player.Library.Length - library);
                int before = player.Hand.Count;
                player.Policy.Activate();
                Assert.Equal(before + drawn, player.Hand.Count);
                Assert.Equal(optional && library > count ? 39 : 40, seat.Life);
                Assert.Equal(remainingFood, player.ResourceTokenCount(GoldfishTokenType.Food));
            }
        });
    }

    private static GoldfishCard Read(string name, string type, string text, GoldfishCardRules rules)
    {
        var source = Card(name, type, text, "{2}", 2);
        var (_, library) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = source, Quantity = 1 }], rules);
        return Assert.Single(library);
    }
}
