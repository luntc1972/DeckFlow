using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed partial class GoldfishLandSagaTests
{
    private const string Name = "Urza's Saga";
    private const string First = "I — This Saga gains \"{T}: Add {C}.\"";
    private const string Second = "II — This Saga gains \"{2}, {T}: Create a 0/0 colorless Construct artifact creature token with 'This token gets +1/+1 for each artifact you control.'\"";
    private const string Third = "III — Search your library for an artifact card with mana cost {0} or {1}, put it onto the battlefield, then shuffle.";
    private const string Text = "(As this Saga enters and after your draw step, add a lore counter. Sacrifice after III.)\n"
        + First + "\n" + Second + "\n" + Third;
    private static GoldfishScript Script => new() { KeepDeckOrder = true, KeepOpeningHand = true };
    private static GoldfishCard Sparse => Land with { Name = Name, LandMana = new Mana(ManaColor.Colorless, 1) };

    [Fact]
    public void Profile_QuotedGrantRequiresExactText_MismatchedOrDisabledNeverGivesFreeMana()
    {
        var rules = GoldfishCardRules.Default;
        var enabled = Read(Name, Text, rules);
        Assert.Equal(3, enabled.Lines.Count);
        Assert.All(enabled.Lines, line => Assert.Equal(GoldfishLineStatus.Read, line.Status));
        Assert.Equal(0, enabled.LandMana.Amount);
        var disabled = LocalRules($$"""{"card":"{{Name}}","enabled":false}""");
        Check(disabled, Read(Name, Text, disabled));
        Check(disabled, Sparse);
        Check(rules, Read(Name, Text.Replace("{2}", "{4}"), rules));
        Check(rules, Read(Name, Text + "\n" + First, rules));

        static void Check(GoldfishCardRules rules, GoldfishCard card)
        {
            var player = Open(rules, card);
            Place(player, 1);
            Assert.Equal(0, player.Mana.Available);
            player.Proliferate();
            player.Proliferate();
            Assert.Single(player.Board);
        }
    }

    [Theory]
    [InlineData("colorless", "{C}")]
    [InlineData("green", "{G}")]
    public void Profile_NewNameAndTwoChapters_GrantsManaThenSearchesAndSacrifices(string color, string symbol)
    {
        const string name = "Old Story";
        const string finale = "II — Search your library for an artifact card with mana cost {1}, put it onto the battlefield, then shuffle.";
        var rules = LocalRules("""
            { "card":"Old Story","note":"A shorter story.","saga":{"chapters":[
              {"number":1,"line":"I — This Saga gains \"{T}: Add {C}.\"","action":"grantTapMana","colors":["colorless"],"amount":1},
              {"number":2,"line":"II — Search your library for an artifact card with mana cost {1}, put it onto the battlefield, then shuffle.",
               "action":"searchToBattlefield","type":"artifact","printedCosts":["{1}"],"shuffle":true}
            ]} }
            """.Replace("colorless", color).Replace("{C}", symbol));
        var first = First.Replace("{C}", symbol);
        var card = Read(name, first + "\n" + finale, rules);
        Assert.Throws<InvalidDataException>(() => Read(name, first + "\n" + first + "\n" + finale, rules));
        var player = Open(rules, card, Blank, Blank, Blank, Blank, Blank, Blank, Artifact("{0}"), Artifact("{1}"));
        Place(player, 1);
        Assert.Equal(1, player.Mana.Available);
        Assert.True(player.Mana.Pay(GoldfishCostParser.Parse(symbol), spend: false));
        Assert.True(player.WouldProliferateChangeAnything());
        player.Proliferate();
        Assert.Equal(9, Assert.Single(player.Board).Id);
        Assert.Contains(1, player.Graveyard);
        Assert.Equal(1, player.Mana.Available);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("{W/P}", false)]
    [InlineData("{C}", false)]
    [InlineData("{U}", false)]
    [InlineData("{X}", false)]
    [InlineData("{W/U}", false)]
    [InlineData("{2}", false)]
    [InlineData("{0}", true)]
    [InlineData("{1}", true)]
    public void Proliferate_ChapterSearch_MatchesPrintedCostOnly(string? cost, bool eligible)
    {
        var rules = GoldfishCardRules.Default;
        var player = Open(rules, Read(Name, Text, rules), Blank, Blank, Blank, Blank, Blank, Blank, Artifact(cost));
        Place(player, 1);
        player.Proliferate();
        player.Proliferate();

        Assert.Equal(eligible, player.Board.Exists(p => p.Id == 8));
        Assert.Contains(1, player.Graveyard);
        Assert.DoesNotContain(8, player.Hand);
    }

    [Fact]
    public void Proliferate_MultipleSagasAndDoubledCounters_QueueEveryCrossedChapter()
    {
        var doubling = Creature("Doubler", 1) with
        {
            Effects = [new Effect(EffectKind.DoubleProliferate, Trigger.Continuous, 2)],
        };
        var player = Open(GoldfishCardRules.Default, Sparse, Sparse, doubling, Blank, Blank, Blank, Blank,
            Artifact("{1}"), Artifact("{0}"));
        Place(player, 1);
        Place(player, 2);
        Assert.True(player.Hand.Remove(3));
        player.Resolve(3);
        player.Proliferate();

        Assert.Contains(1, player.Graveyard);
        Assert.Contains(2, player.Graveyard);
        Assert.Contains(player.Board, p => p.Id == 8);
        Assert.Contains(player.Board, p => p.Id == 9);
    }

    [Fact]
    public void Pay_OnlyAlternativeIsTreasure_UsesSagaAndKeepsTreasure()
    {
        var player = Open(GoldfishCardRules.Default, Sparse);
        Place(player, 1);
        player.Proliferate();
        player.MakeTokens(GoldfishTokenType.Treasure, 1);
        Assert.True(player.Mana.Pay(new Cost { Generic = 1 }));
        Assert.True(player.Board[0].Tapped);
        Assert.Equal(1, player.ResourceTokenCount(GoldfishTokenType.Treasure));
    }

    [Fact]
    public void Pay_ChapterTwoAndSacrificeOutlet_KeepsTappedLand()
    {
        var player = Open(GoldfishCardRules.Default, Sparse, Land, Spell("Rain of Filth", 1));
        Place(player, 1);
        Place(player, 2);
        player.Proliferate();
        var saga = player.Board[0];
        var other = player.Board[1];
        player.Tap(other);
        Assert.True(player.Hand.Remove(3));
        player.Resolve(3);
        Assert.True(player.Mana.Pay(GoldfishCostParser.Parse("{B}"), spend: false));
        Assert.True(player.Mana.Pay(new Cost { Generic = 1 }));
        Assert.True(saga.Tapped);
        Assert.Contains(other, player.Board);
    }

    [Fact]
    public void Pay_ChapterTwoAndChargeSource_SparesChargesUnlessColorRequiresOne()
    {
        var battery = Blank with { IsPermanent = true, Types = CardType.Artifact, ChargeMana = true };
        var player = Open(GoldfishCardRules.Default, Sparse, battery);
        Place(player, 1);
        player.Proliferate();
        Assert.True(player.Hand.Remove(2));
        player.Resolve(2);
        var artifact = Assert.Single(player.Board, p => p.Id == 2);
        artifact.Charge = 2;
        Assert.True(player.Mana.Pay(new Cost { Generic = 1 }));
        Assert.True(player.Board[0].Tapped);
        Assert.Equal(2, artifact.Charge);
        Assert.True(player.Mana.Pay(GoldfishCostParser.Parse("{B}")));
        Assert.Equal(1, artifact.Charge);
    }

    [Fact]
    public void Pay_ForecastWithUnspentSaga_IncludesItsMana()
    {
        var player = Open(GoldfishCardRules.Default, Sparse, Land, Land, Land);
        for (int id = 1; id <= 4; id++)
        {
            Place(player, id);
        }
        player.Proliferate();
        Span<int> remaining = stackalloc int[1];
        Assert.True(player.Mana.Pay(new Cost { Generic = 1 }, spend: false, manaLeft: remaining));
        Assert.Equal(3, remaining[0]);
        Assert.Equal(4, player.Mana.Available);
    }

    [Fact]
    public void Pay_ChapterTwoCanCreateConstruct_UsesOtherManaFirstAndNeverSelfPays()
    {
        var player = Open(GoldfishCardRules.Default, Sparse, Land, Land, Land);
        for (int id = 1; id <= 4; id++)
        {
            Place(player, id);
        }
        var source = player.Board[0];
        Assert.Equal(4, player.Mana.Available);
        player.Proliferate();
        Assert.True(player.Mana.Pay(new Cost { Generic = 1 }));
        Assert.False(source.Tapped);
        player.ActivateLandModels();
        Assert.True(source.Tapped);
        Assert.Single(player.Board, piece => piece.Card.ScalingToken == GoldfishScalingToken.All["construct"]);
        Assert.Equal(0, player.Mana.Available);
        player.StartOwnTurn();
        player.Board[1].Tapped = true;
        player.Board[2].Tapped = true;
        player.ActivateLandModels();
        Assert.False(source.Tapped);
        Assert.Single(player.Board, piece => piece.Card.ScalingToken == GoldfishScalingToken.All["construct"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PlayOwnTurn_PrecombatMain_ChaptersAfterDrawAndFinalResponseBeforeSearch(bool stack)
    {
        var decks = Create();
        decks[0] = Deck([Blank], [Sparse, Land, Land, Blank, Blank, Blank, Blank, Blank, Blank, Artifact("{1}")]);
        GoldfishPlayer? pending = null;
        bool chapterOneWaited = false;
        bool paid = false;
        bool madeBeforeSearch = false;
        int phase = 0;
        var pilot = stack ? new GoldfishStackPilot
        {
            UseCardModels = true,
            BeforePriority = _ =>
            {
                if (pending is null)
                {
                    return;
                }
                if (phase == 1 && pending.Mana.Available == 0)
                {
                    chapterOneWaited = true;
                }
                if (phase != 3 || !pending.Board.Exists(p => p.Id == 1 && p.Tapped))
                {
                    return;
                }
                Assert.Contains(9, pending.Hand);
                Assert.Equal(0, pending.Mana.Available);
                paid = true;
                madeBeforeSearch |= Tokens(pending) == 2 && !pending.Board.Exists(piece => piece.Id == 10);
            },
        } : null;
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3], Script, stackPilot: pilot);
        game.Run(default, seat =>
        {
            if (seat.Position != 0 || phase >= 3)
            {
                return;
            }
            var player = seat.Player;
            phase++;
            pending = player;
            if (phase == 1)
            {
                Place(player, 1);
                pilot?.FinishModelAction();
                Assert.Equal(1, player.Mana.Available);
                Place(player, 2);
                Place(player, 3);
                player.ActivateLandModels();
                Assert.Equal(0, Tokens(player));
            }
            else
            {
                Assert.Contains(player.Board, p => p.Id == 1);
                player.PlayOwnTurn();
                Assert.Equal(phase - 1, Tokens(player));
                if (phase == 3)
                {
                    Assert.Contains(1, player.Graveyard);
                    Assert.Contains(player.Board, p => p.Id == 10);
                }
            }
            pending = null;
        });
        Assert.Equal(3, phase);
        if (stack)
        {
            Assert.True(chapterOneWaited);
            Assert.True(paid);
            Assert.True(madeBeforeSearch);
        }
    }

    [Fact]
    public void Proliferate_SimultaneousChapters_UsesSecondGrantBeforeSacrificeInsteadOfFloating()
    {
        var decks = Create();
        decks[0] = Deck([Blank], [Sparse, Land, Land, Blank, Blank, Blank, Blank, Artifact("{0}")]);
        var pilot = new GoldfishStackPilot { UseCardModels = true };
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3], Script, stackPilot: pilot);
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var player = seat.Player;
            Place(player, 1);
            Place(player, 2);
            Place(player, 3);
            pilot.FinishModelAction();
            player.Proliferate();
            player.Proliferate();
            pilot.FinishModelAction();

            Assert.Equal(1, Tokens(player));
            Assert.Contains(1, player.Graveyard);
            Assert.Contains(player.Board, p => p.Id == 8);
            Assert.Equal(0, player.Mana.Available);
        });
    }

    [Fact]
    public void Proliferate_SourceLeavesAndReturns_ChapterSearchSurvivesWithoutSacrificingNewObject()
    {
        var decks = Create();
        decks[0] = Deck([Blank], [Sparse, Blank, Blank, Blank, Blank, Blank, Blank, Artifact("{0}")]);
        GoldfishPlayer? pending = null;
        bool responded = false;
        var pilot = new GoldfishStackPilot
        {
            UseCardModels = true,
            BeforePriority = _ =>
            {
                if (pending is null || responded)
                {
                    return;
                }
                responded = true;
                pending.ReturnToHand(Assert.Single(pending.Board));
                Place(pending, 1);
            },
        };
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3], Script, stackPilot: pilot);
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var player = seat.Player;
            Place(player, 1);
            pilot.FinishModelAction();
            player.Proliferate();
            pilot.FinishModelAction();
            player.Proliferate();
            pending = player;
            pilot.FinishModelAction();
            pending = null;
            Assert.Contains(player.Board, p => p.Id == 1);
            Assert.Contains(player.Board, p => p.Id == 8);
            Assert.DoesNotContain(1, player.Graveyard);
            Assert.Equal(1, player.Mana.Available);
        });
        Assert.True(responded);
    }

    private static int Tokens(GoldfishPlayer player) =>
        player.Board.Count(piece => piece.Card.ScalingToken == GoldfishScalingToken.All["construct"]);

    private static GoldfishCard Read(string name, string oracle, GoldfishCardRules rules) =>
        Profile(Card(name, "Enchantment Land — Urza's Saga", oracle) with { ProducedMana = ["C"] }, rules);

    private static GoldfishCard Artifact(string? cost) =>
        Profile(Card("Relic " + cost, "Artifact", "", cost, 1), GoldfishCardRules.Default);

    private static GoldfishCard Profile(DeckFlow.Core.Manabase.ScryfallCardData source, GoldfishCardRules rules)
    {
        var (_, library) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = source, Quantity = 1 }], rules);
        return Assert.Single(library);
    }

    private static GoldfishPlayer Open(GoldfishCardRules rules, params GoldfishCard[] cards)
    {
        var deck = Deck([Blank], cards) with { CardRules = rules };
        var player = new GoldfishGame(deck, null, 1, 0, new GoldfishStatistics(), Script).Player!;
        player.Open();
        player.StartOwnTurn();
        return player;
    }

    private static void Place(GoldfishPlayer player, int id)
    {
        Assert.True(player.Hand.Remove(id));
        player.EnterLand(id);
    }
}
