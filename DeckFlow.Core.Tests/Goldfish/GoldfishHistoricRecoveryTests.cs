using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishHistoricRecoveryTests
{
    private const string Name = "Samwise Gamgee";
    private const string Food = "Whenever another nontoken creature you control enters, create a Food token.";
    private const string Return = "Sacrifice three Foods: Return target historic card from your graveyard to your hand.";
    private const string Oracle = Food + "\n" + Return;
    private const string Second = "Village Planner";
    private const string Alternate = "Sacrifice two Foods: Return target creature card from your graveyard to your hand.";
    private const string Local = """
        {"card":"Village Planner","note":"Exchange Food for a creature.",
         "abilities":[{"line":"Sacrifice two Foods: Return target creature card from your graveyard to your hand.",
          "requires":"creature","when":"activation","kind":"graveyardToHand","target":"creature","sacrificeFood":2}]}
        """;
    private static GoldfishCard Machine => Read("Nuka-Cola Vending Machine", "Artifact",
        "{1}, {T}: Create a Food token.\nWhenever you sacrifice a Food, create a tapped Treasure token.");
    private static GoldfishCard Relic => Blank with { Name = "Relic", Types = CardType.Artifact, IsPermanent = true };
    private static GoldfishCard Cook => Read(Name, "Legendary Creature", Oracle);

    [Fact]
    public void Profile_ClauseAndRecovery_IndependentBindingsAndWholeCardDisable()
    {
        var card = Cook;
        Assert.Equal(GoldfishCardStatus.Full, card.ReadingStatus);
        Assert.Equal(2, card.Effects.Count);
        Assert.False(GoldfishRuleOwnership.OwnsNativeLine(card, Return));
        Assert.Single(Read(Name, "Legendary Creature", Food).Effects);
        Assert.Single(Read(Name, "Legendary Creature", Return).Effects);
        var rules = LocalRules("""{"card":"Samwise Gamgee","enabled":false}""");
        var disabled = Read(Name, "Legendary Creature", Oracle, rules);
        Assert.Empty(disabled.Effects);
        Assert.Single(Read(Second, "Creature", Food, rules).Effects);
        var player = Open(rules, disabled, Relic, Land with { Name = "Academy Ruins" });
        Deploy(player, 1);
        Bury(player, 2);
        player.MakeTokens(GoldfishTokenType.Food, 3);
        player.Policy.Activate();
        Assert.DoesNotContain(2, player.Hand);
        Assert.Contains(2, player.Graveyard);
        Assert.Equal(3, player.ResourceTokenCount(GoldfishTokenType.Food));
    }

    [Fact]
    public void Profile_CompleteReplacement_RequiresBothBindings()
    {
        var rules = LocalRules($$"""
            {"card":"Samwise Gamgee","note":"Both parts.",
             "clause":{"text":"create a Food token","when":"otherNontokenCreatureEnters",
                       "action":"createToken","token":"food","count":1},
             "abilities":[{"line":"{{Return}}","requires":"creature","when":"activation",
                           "kind":"graveyardToHand","target":"historic","sacrificeFood":3}]}
            """);
        Assert.Equal(2, Read(Name, "Legendary Creature", Oracle, rules).Effects.Count);
        Assert.Throws<InvalidDataException>(() => Read(Name, "Legendary Creature", Food, rules));
        Assert.Throws<InvalidDataException>(() => Read(Name, "Legendary Creature", Return, rules));
        Assert.Throws<InvalidDataException>(() => LocalRules($$"""
            {"card":"Samwise Gamgee","note":"Missing instruction.",
             "abilities":[{"line":"{{Return}}","requires":"creature","when":"activation",
                           "kind":"graveyardToHand","target":"historic","sacrificeFood":3}]}
            """));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Load_ClauseAndAbilities_RejectsOtherOrExtraAbilities(bool includeRecovery)
    {
        const string recovery = """
            {"line":"Sacrifice two Foods: Return target creature card from your graveyard to your hand.",
             "requires":"creature","when":"activation","kind":"graveyardToHand","target":"creature","sacrificeFood":2},
            """;
        var error = Assert.Throws<InvalidDataException>(() => LocalRules($$"""
            {"card":"Village Planner","note":"Unrelated ability.",
             "clause":{"text":"create a Food token","when":"otherNontokenCreatureEnters",
                       "action":"createToken","token":"food","count":1},
             "abilities":[{{(includeRecovery ? recovery : "")}}
                {"line":"Sacrifice a Food: Draw a card.","requires":"creature","when":"activation",
                 "kind":"draw","count":1,"sacrificeFood":1}]}
            """));
        Assert.Contains("abilities", error.Message);
    }

    [Theory]
    [InlineData("two Foods", "three Foods")]
    [InlineData("target creature", "target artifact")]
    [InlineData("two Foods", "two Treasures")]
    public void Load_MismatchedPrintedCostOrTarget_RejectsDefinition(string before, string after)
    {
        Assert.Throws<InvalidDataException>(() => LocalRules(Local.Replace(before, after)));
    }

    [Theory]
    [InlineData("Artifact Creature", true)]
    [InlineData("Artifact", true)]
    [InlineData("Legendary Land", true)]
    [InlineData("Enchantment — Saga", true)]
    [InlineData("Creature", false)]
    public void Activate_HistoricFilter_RespectsPrintedTypesAndRequiresFullCost(string type, bool eligible)
    {
        var target = Read("Test target", type, "");
        var player = Open(GoldfishCardRules.Default, Cook, target);
        Deploy(player, 1);
        Bury(player, 2);
        player.MakeTokens(GoldfishTokenType.Food, 2);
        player.Policy.Activate();
        Assert.Equal(2, player.ResourceTokenCount(GoldfishTokenType.Food));
        Assert.Contains(2, player.Graveyard);
        player.MakeTokens(GoldfishTokenType.Food, 1);
        player.Policy.Activate();
        Assert.Equal(eligible, player.Hand.Contains(2));
        Assert.Equal(!eligible, player.Graveyard.Contains(2));
        Assert.Equal(eligible ? 0 : 3, player.ResourceTokenCount(GoldfishTokenType.Food));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Activate_SecondName_RepeatsVariableCostAndTargetWithoutDoctorModel(bool stack)
    {
        var rules = LocalRules(Local);
        var source = Read(Second, "Creature", Alternate, rules);
        var deck = Deck([Blank], [source, Relic with { ManaValue = 9 }, TableTestDecks.Creature("Scout", 1),
            TableTestDecks.Creature("Second scout", 1)]) with
        {
            CardRules = rules,
        };
        var game = Table(deck, stack ? new GoldfishStackPilot { UseCardModels = true } : null);
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var player = seat.Player;
            Deploy(player, 1);
            Bury(player, 2);
            Bury(player, 3);
            Bury(player, 4);
            player.MakeTokens(GoldfishTokenType.Food, 4);
            player.Policy.Activate();
            Assert.Contains(2, player.Graveyard);
            Assert.Contains(3, player.Hand);
            Assert.Contains(4, player.Hand);
            Assert.Equal(0, player.ResourceTokenCount(GoldfishTokenType.Food));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Activate_InsufficientMixedCostOrNoTarget_ConsumesNothing(bool stack)
    {
        var food = Read("Biscuit", "Artifact — Food", "");
        var deck = Deck([Blank], [Cook, Machine, food, Relic]);
        var game = Table(deck, stack ? new GoldfishStackPilot { UseCardModels = true } : null);
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var player = seat.Player;
            Deploy(player, 1);
            Deploy(player, 2);
            Deploy(player, 3);
            player.MakeTokens(GoldfishTokenType.Food, 2);
            player.Policy.Activate();
            Assert.Equal(2, player.ResourceTokenCount(GoldfishTokenType.Food));
            Assert.Contains(player.Board, piece => piece.Id == 3);
            Assert.Empty(player.Graveyard);

            Assert.True(player.TrySacrificeTokens(GoldfishTokenType.Food, 1));
            Bury(player, 4);
            player.Policy.Activate();
            Assert.Equal(1, player.ResourceTokenCount(GoldfishTokenType.Food));
            Assert.Equal(1, player.ResourceTokenCount(GoldfishTokenType.Treasure));
            Assert.Contains(player.Board, piece => piece.Id == 3);
            Assert.Contains(4, player.Graveyard);
        });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Activate_MixedPayment_UsesTokensThenLowValueFoodOnce(bool stack, bool creature)
    {
        var cheap = Read("Biscuit", creature ? "Artifact Creature — Food" : "Artifact — Food", "") with { ManaValue = 1 };
        var costly = Read("Feast", "Artifact — Food", "") with { ManaValue = 5 };
        var watcher = Relic with
        {
            Effects = [new Effect(EffectKind.LifeGain, Trigger.TokenSacrificed, 1),
                new Effect(EffectKind.LifeGain, Trigger.CreatureDies, 5)],
        };
        var deck = Deck([Blank], [Cook, Machine, cheap, costly, watcher, Relic]);
        var game = Table(deck, stack ? new GoldfishStackPilot { UseCardModels = true } : null);
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var player = seat.Player;
            // Put the Food creature down before the cook so there are exactly two Food tokens.
            foreach (int id in new[] { 3, 1, 2, 4, 5 })
            {
                Deploy(player, id);
            }
            player.Tap(player.Board.Single(piece => piece.Id == 3));
            Bury(player, 6);
            player.MakeTokens(GoldfishTokenType.Food, 2, tapped: true);
            player.Policy.Activate();
            Assert.Equal(0, player.ResourceTokenCount(GoldfishTokenType.Food));
            Assert.Contains(3, player.Graveyard);
            Assert.Contains(player.Board, piece => piece.Id == 4);
            Assert.Contains(6, player.Hand);
            Assert.Equal(creature ? 47 : 42, player.Driver.Life);
            Assert.Equal(3, player.ResourceTokenCount(GoldfishTokenType.Treasure));
            Assert.All(player.Board.Where(piece => piece.ResourceToken == GoldfishTokenType.Treasure),
                piece => Assert.True(piece.Tapped));
        });
    }

    [Theory]
    [InlineData("sourceRemoved", true)]
    [InlineData("targetRemoved", false)]
    [InlineData("targetReturned", false)]
    public void Activate_Pilot_AnnouncesAndPaysBeforeResponsesAndRechecksSlot(string response, bool succeeds)
    {
        var deck = Deck([Blank], [Cook, Machine, Relic with { ManaValue = 8 }, Relic]);
        bool retry = response == "targetRemoved";
        int foods = retry ? 6 : 3;
        GoldfishPlayer? paying = null;
        bool responded = false;
        GoldfishStackPilot pilot = null!;
        pilot = new GoldfishStackPilot
        {
            UseCardModels = true,
            RecordTrace = true,
            BeforePriority = _ =>
            {
                if (paying is null || responded || paying.ResourceTokenCount(GoldfishTokenType.Food) != foods - 3)
                {
                    return;
                }
                Assert.Equal(4, pilot.Depth);
                Assert.Equal(0, paying.ResourceTokenCount(GoldfishTokenType.Treasure));
                Assert.Contains(3, paying.Graveyard);
                if (response == "sourceRemoved")
                {
                    paying.Remove(paying.Board.Single(piece => piece.Id == 1));
                }
                else
                {
                    Assert.True(paying.TakeFromGraveyard(3));
                    if (response == "targetReturned")
                    {
                        paying.RecordGraveyardCard(3);
                    }
                }
                responded = true;
            },
        };
        var game = Table(deck, pilot);
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var player = seat.Player;
            Deploy(player, 1);
            Deploy(player, 2);
            Bury(player, 3);
            Bury(player, 4);
            player.MakeTokens(GoldfishTokenType.Food, foods);
            paying = player;
            player.Policy.Activate();
            paying = null;
            Assert.True(responded);
            Assert.Equal(succeeds, player.Hand.Contains(3));
            Assert.Equal(retry, player.Hand.Contains(4));
            Assert.Equal(!retry, player.Graveyard.Contains(4));
            Assert.Equal(response == "targetReturned", player.Graveyard.Contains(3));
            Assert.Equal(foods, player.ResourceTokenCount(GoldfishTokenType.Treasure));
            Assert.Equal(!succeeds, pilot.Trace.Any(row => row.Contains("AllTargetsIllegal", StringComparison.Ordinal)));
        });
    }

    private static TableGame Table(GoldfishDeck deck, GoldfishStackPilot? pilot) =>
        new([deck, Deck([Blank], []), Deck([Blank], []), Deck([Blank], [])], 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);

    private static GoldfishPlayer Open(GoldfishCardRules rules, params GoldfishCard[] cards)
    {
        var deck = Deck([Blank], cards) with { CardRules = rules };
        var script = new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true };
        var player = new GoldfishGame(deck, null, 1, 0, new GoldfishStatistics(), script).Player!;
        player.Open();
        return player;
    }

    private static GoldfishCard Read(string name, string type, string text, GoldfishCardRules? rules = null)
    {
        var source = Card(name, type, text);
        var (_, library) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = source, Quantity = 1 }],
            rules ?? GoldfishCardRules.Default);
        return Assert.Single(library);
    }

    private static void Deploy(GoldfishPlayer player, int id)
    {
        Assert.True(player.Hand.Remove(id));
        player.Resolve(id);
    }

    private static void Bury(GoldfishPlayer player, int id)
    {
        Assert.True(player.Hand.Remove(id));
        player.RecordGraveyardCard(id);
    }
}
