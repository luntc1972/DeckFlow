using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishForeshadowTests
{
    private const string Name = "Ominous Seas";
    private const string Printed = """
        Whenever you draw a card, put a foreshadow counter on this enchantment.
        Remove eight foreshadow counters from this enchantment: Create an 8/8 blue Kraken creature token.
        Cycling {2} ({2}, Discard this card: Draw a card.)
        """;
    private const string Draw = "Whenever you draw a card, put two foreshadow counters on this enchantment.";
    private const string Activate = "Remove three foreshadow counters from this enchantment: Create a 2/4 green Wolf creature token.";
    private const string Local = $$"""
        {
          "card": "Mirage",
          "note": "Counters pay for a token.",
          "abilities": [
            {
              "requires": "enchantment", "when": "cardDrawn", "kind": "addSourceCounters",
              "counter": "foreshadow", "count": 2, "line": "{{Draw}}"
            },
            {
              "requires": "enchantment", "when": "activation", "kind": "createCreatureToken",
              "cost": { "counter": "foreshadow", "count": 3 },
              "power": 2, "toughness": 4, "subtype": "Wolf", "color": "green", "line": "{{Activate}}"
            }
          ]
        }
        """;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Profile_NamedAndGenericWording_DisableRemovesOnlyPrintedPair(bool named)
    {
        string text = named ? Printed.Replace("this enchantment", Name) : Printed;
        var card = Read(Name, text);
        Assert.True(card.PrintedAbilitiesBound);
        Assert.Equal(2, card.CyclingCost?.Generic);
        Assert.Single(card.Effects, effect => effect.Kind == EffectKind.ForeshadowCounter);
        Assert.Single(card.Effects, effect => effect.ActivationForeshadowCost == 8);

        var disabled = Read(Name, text, """{"card":"Ominous Seas","enabled":false}""");
        Assert.Equal(2, disabled.CyclingCost?.Generic);
        Assert.False(disabled.PrintedAbilitiesBound);
        Assert.DoesNotContain(disabled.Effects, effect => effect.Kind is EffectKind.ForeshadowCounter or EffectKind.Tokens);
        Assert.False(Read(Name, text.Replace("8/8", "8/9")).PrintedAbilitiesBound);
    }

    [Theory]
    [InlineData("\"count\": 3", "\"count\": 0")]
    [InlineData("\"count\": 2", "\"count\": 3")]
    [InlineData("\"power\": 2", "\"power\": 0")]
    [InlineData("\"toughness\": 4", "\"toughness\": 9")]
    [InlineData("\"green\"", "\"colorless\"")]
    [InlineData("\"foreshadow\"", "\"charge\"")]
    [InlineData("\"Wolf\"", "\"Beast\"")]
    [InlineData("\"cardDrawn\"", "\"activation\"")]
    [InlineData("\"enchantment\"", "\"creature\"")]
    public void Load_InconsistentPrintedDetails_RejectsRule(string from, string to) =>
        Assert.Throws<InvalidDataException>(() => GoldfishMerchantTests.LocalRules(Local.Replace(from, to)));

    [Fact]
    public void Profile_StaleOrAmbiguousName_RejectsBothEffects()
    {
        string text = Draw + "\n" + Activate;
        Assert.Throws<InvalidDataException>(() => Read("Mirage", text.Replace("this enchantment", "Another"), Local));
        Assert.Throws<InvalidDataException>(() => Read("Mirage", text + "\n" + Draw.Replace("this enchantment", "Mirage"), Local));
        Assert.Throws<InvalidDataException>(() => Read("Mirage", text, Local, "Creature"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Activate_DifferentNameAndStats_SpendsExactlyThreeCounters(bool useStack)
    {
        var source = Read("Mirage", (Draw + "\n" + Activate).Replace("this enchantment", "Mirage"), Local);
        var pilot = useStack ? new GoldfishStackPilot { UseCardModels = true } : null;
        Play(source, pilot, player =>
        {
            var permanent = Assert.Single(player.Board);
            player.Draw(1);
            pilot?.FinishModelAction();
            Assert.Equal(2, permanent.ForeshadowCounters);
            player.Policy.Activate();
            Assert.Single(player.Board);
            Assert.Equal(2, permanent.ForeshadowCounters);
            player.Draw(1);
            pilot?.FinishModelAction();
            player.Policy.Activate();
            player.Policy.Activate();
            Assert.Equal(1, permanent.ForeshadowCounters);
            Assert.False(permanent.Tapped);
            var token = Assert.Single(player.Board, piece => piece.Creature);
            Assert.Equal(2, GoldfishEffects.Power(player, token));
            Assert.Equal(4, GoldfishEffects.Toughness(player, token));
            Assert.Equal(ManaColor.Green, token.Card.CreatureColors);
            Assert.Contains(token.Card.CreatureSubtypes, subtype => subtype.Equals("Wolf", StringComparison.OrdinalIgnoreCase));
        });
    }

    [Fact]
    public void Activate_SourceLeavesAfterPayment_CreatesTokenOnlyOnResolution()
    {
        Action? respond = null;
        var pilot = new GoldfishStackPilot { UseCardModels = true, BeforePriority = _ => respond?.Invoke() };
        Play(Read(Name, Printed), pilot, player =>
        {
            var source = Assert.Single(player.Board);
            source.ForeshadowCounters = 8;
            respond = () =>
            {
                respond = null;
                Assert.Equal(0, source.ForeshadowCounters);
                Assert.Single(player.Board);
                player.RemoveFromBoard(source);
            };
            player.Policy.Activate();
            Assert.Null(respond);
            Assert.True(source.Removed);
            var token = Assert.Single(player.Board);
            Assert.Equal(8, GoldfishEffects.Power(player, token));
            Assert.Equal(ManaColor.Blue, token.Card.CreatureColors);
        });
    }

    private static void Play(GoldfishCard source, GoldfishStackPilot? pilot, Action<GoldfishPlayer> act)
    {
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [source]);
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            Assert.True(active.Player.Cast(1, free: true));
            act(active.Player);
            Assert.Null(pilot?.StopReason);
        });
    }

    private static GoldfishCard Read(string name, string oracle, string? local = null, string type = "Enchantment")
    {
        var deck = GoldfishCardProfiler.Profile([
            new DeckCardEntry { Card = Card("Leader", "Legendary Creature", ""), IsCommander = true, Quantity = 1 },
            new DeckCardEntry { Card = Card(name, type, oracle, "{1}{U}", 2), Quantity = 1 },
            new DeckCardEntry { Card = Card("Filler", "Artifact", ""), Quantity = 59 },
        ], cardRules: local is null ? GoldfishCardRules.Default : GoldfishMerchantTests.LocalRules(local));
        return deck.Library.Single(card => card.Name == name);
    }
}
