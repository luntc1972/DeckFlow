using System.Text.Json;
using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishLifeDrawTests
{
    private const string Counsel = "Niv-Mizzet, Ghost Counsel";
    private const string Revenant = "Starving Revenant";
    private const string Archivist = "Hallowed Archivist";
    private const string Watcher = "Grave Watcher";
    private const string Draw = "Whenever you gain life, you may pay that much life. If you do, draw that many cards.";
    private const string Drain = "{T}: Each opponent loses 2 life and you gain 3 life.";
    private const string Entry = "When this creature enters, surveil 3. Then for each card you put on top of your library, you draw a card and you lose 2 life.";
    private const string Target = "Descend 4 — Whenever you draw a card, if there are four or more permanent cards in your graveyard, target opponent loses 2 life and you gain 1 life.";
    private const string PrintedDrain = "{T}: Each opponent loses 1 life and you gain 1 life.";
    private const string PrintedEntry = "When this creature enters, surveil 2. Then for each card you put on top of your library, you draw a card and you lose 3 life.";
    private const string PrintedTarget = "Descend 8 — Whenever you draw a card, if there are eight or more permanent cards in your graveyard, target opponent loses 1 life and you gain 1 life.";

    private static string DrawRule => JsonSerializer.Serialize(new
    {
        card = Archivist,
        note = "Draw after gaining life.",
        abilities = new object[]
        {
            new { line = Draw, requires = "creature", when = "lifeGained", kind = "payGainedLifeToDraw" },
            new { line = Drain, requires = "creature", when = "activation", kind = "drainOpponents", count = 2, gain = 3, tap = true },
        },
    });

    private static string WatchRule => JsonSerializer.Serialize(new
    {
        card = Watcher,
        note = "Drain after drawing a card with four permanents in the graveyard.",
        abilities = new object[]
        {
            new { line = Entry, requires = "creature", when = "enters", kind = "surveilThenDraw", count = 3, lifeLoss = 2 },
            new { line = Target, requires = "creature", when = "cardDrawn", kind = "drainTargetOpponent", minimumGraveyardPermanents = 4, count = 2, gain = 1 },
        },
    });

    [Theory]
    [InlineData(Counsel, Draw + "\n" + PrintedDrain)]
    [InlineData(Revenant, PrintedEntry + "\n" + PrintedTarget)]
    public void Profile_DisabledOrStalePair_DropsBothAbilities(string name, string text)
    {
        var disabled = LocalRules(JsonSerializer.Serialize(new { card = name, enabled = false }));
        Assert.Empty(Read(name, text, disabled).Effects);
        Assert.Empty(Read(name, text + " Draw another card.", GoldfishCardRules.Default).Effects);
        var printed = Read(name, text, GoldfishCardRules.Default);
        Assert.Equal(2, printed.Effects.Count);
        Assert.Equal(GoldfishCardStatus.Full, printed.ReadingStatus);
    }

    [Fact]
    public void Load_MismatchedPrintedAmountsOrCosts_RejectsDefinition()
    {
        foreach (var rule in new[]
        {
            DrawRule.Replace("\"tap\":true", "\"tap\":false"),
            DrawRule.Replace("\"gain\":3", "\"gain\":2"),
            DrawRule.Replace("\"lifeGained\"", "\"activation\""),
            WatchRule.Replace("\"count\":3", "\"count\":1"),
            WatchRule.Replace("\"lifeLoss\":2", "\"lifeLoss\":1"),
            WatchRule.Replace("\"minimumGraveyardPermanents\":4", "\"minimumGraveyardPermanents\":8"),
            WatchRule.Replace("\"gain\":1", "\"gain\":0"),
        })
        {
            Assert.Throws<InvalidDataException>(() => LocalRules(rule));
        }
    }

    [Theory]
    [InlineData(false, 2, false)]
    [InlineData(false, 3, false)]
    [InlineData(true, 2, false)]
    [InlineData(true, 3, false)]
    [InlineData(true, 3, true)]
    public void Activate_AlternateName_PaysTheFullGainOnlyIfTheLibrarySuffices(bool stack, int cards, bool remove)
    {
        var rules = LocalRules(DrawRule);
        var source = Read(Archivist, Draw + "\n" + Drain, rules) with { HasHaste = true };
        bool sawActivation = false;
        TableGame? responding = null;
        GoldfishStackPilot? pilot = null;
        pilot = stack ? new GoldfishStackPilot
        {
            UseCardModels = true,
            BeforePriority = _ =>
            {
                if (responding is null || sawActivation || pilot!.Depth == 0)
                {
                    return;
                }
                sawActivation = true;
                var player = responding.Seats[0].Player;
                Assert.True(Assert.Single(player.Board).Tapped);
                Assert.Equal(40, responding.Seats[1].Life);
                if (remove)
                {
                    player.Remove(Assert.Single(player.Board));
                }
            },
        } : null;
        Run(source, rules, pilot, game =>
        {
            var seat = game.Seats[0];
            var player = seat.Player;
            player.Resolve(0);
            player.MillFromTop(player.Library.Length - cards);
            int hand = player.Hand.Count;
            responding = game;
            player.Policy.Activate();
            bool draws = !remove && cards >= 3;
            Assert.Equal(stack, sawActivation);
            Assert.Equal(hand + (draws ? 3 : 0), player.Hand.Count);
            Assert.Equal(draws ? 40 : 43, seat.Life);
            Assert.All(game.Seats.Skip(1), target => Assert.Equal(38, target.Life));
        });
    }

    [Theory]
    [InlineData(0, 40, false)]
    [InlineData(2, 40, true)]
    [InlineData(2, 2, false)]
    public void Resolve_SurveilThree_KeepsOneOnlyWhenItCanEnableTheDrainSafely(int grave, int life, bool keep)
    {
        var rules = LocalRules(WatchRule);
        var source = Read(Watcher, Entry + "\n" + Target, rules);
        Run(source, rules, null, game =>
        {
            var seat = game.Seats[0];
            seat.Life = life;
            var player = seat.Player;
            for (int i = 1; i <= grave; i++)
            {
                player.DiscardCard(i);
            }
            int before = player.Hand.Count;
            player.Resolve(0);
            Assert.Equal(before + (keep ? 1 : 0), player.Hand.Count);
            Assert.Equal(grave + (keep ? 2 : 3), player.Graveyard.Count);
            Assert.Equal(keep ? life - 1 : life, seat.Life);
            Assert.Equal(keep ? 2 : 0, game.Seats.Skip(1).Sum(other => 40 - other.Life));
        });
    }

    [Theory]
    [InlineData("normal")]
    [InlineData("lostThreshold")]
    [InlineData("lostTarget")]
    [InlineData("noTarget")]
    [InlineData("notYet")]
    public void Draw_PilotLocksOneTargetAndRechecksDescendBeforeResolution(string change)
    {
        var rules = LocalRules(WatchRule);
        var source = Read(Watcher, Entry + "\n" + Target, rules);
        bool responded = false;
        TableGame? responding = null;
        GoldfishStackPilot pilot = null!;
        pilot = new GoldfishStackPilot
        {
            UseCardModels = true,
            BeforePriority = _ =>
            {
                if (responding is null || responded || pilot.Depth == 0)
                {
                    return;
                }
                responded = true;
                if (change == "lostThreshold")
                {
                    Assert.True(responding.Seats[0].Player.TakeFromGraveyard(1));
                }
                if (change == "lostTarget")
                {
                    responding.Seats[1].ProtectedUntilUntap = true;
                    responding.Seats[2].ProtectedUntilUntap = false;
                }
            },
        };
        Run(source, rules, pilot, game =>
        {
            var seat = game.Seats[0];
            var player = seat.Player;
            player.Board.Add(new GoldfishPlayer.Permanent(player.Card(0), 0, -1, false, false, 2));
            for (int i = 1; i <= (change == "notYet" ? 3 : 4); i++)
            {
                player.DiscardCard(i);
            }
            game.Seats[1].ProtectedUntilUntap = change == "noTarget";
            game.Seats[2].ProtectedUntilUntap = true;
            game.Seats[3].ProtectedUntilUntap = true;
            responding = game;
            pilot.AdvanceTurnAction(() => player.Draw(1));
            Assert.Equal(change is not ("noTarget" or "notYet"), responded);
            Assert.Equal(change == "normal" ? 41 : 40, seat.Life);
            Assert.Equal(change == "normal" ? 38 : 40, game.Seats[1].Life);
            Assert.Equal(40, game.Seats[2].Life);
            responding = null;
        });
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public void Activate_PilotPreparesOnlyAReachableDescendThresholdBeforePassingPriority(int lands)
    {
        var rules = LocalRules(WatchRule);
        var source = Read(Counsel, Draw + "\n" + PrintedDrain, rules) with { HasHaste = true };
        var watcher = Read(Watcher, Entry + "\n" + Target, rules);
        var outlet = Read("Skirge Familiar", "Discard a card: Add {B}.", rules);
        TableGame? responding = null;
        bool observed = false;
        int expected = lands < 4 ? 0 : 4;
        GoldfishStackPilot pilot = null!;
        pilot = new GoldfishStackPilot
        {
            UseCardModels = true,
            BeforePriority = _ =>
            {
                if (responding is null || observed || pilot.Depth != 1)
                {
                    return;
                }
                observed = true;
                var player = responding.Seats[0].Player;
                Assert.True(player.Board.Single(p => p.Id == 0).Tapped);
                Assert.Equal(expected, player.DiscardManaActivations);
                Assert.Equal(40, responding.Seats[1].Life);
            },
        };
        Run(source, rules, pilot, game =>
        {
            var player = game.Seats[0].Player;
            player.Resolve(0);
            Assert.True(player.Hand.Remove(1));
            player.Board.Add(new GoldfishPlayer.Permanent(player.Card(1), 1, -1, false, false, 2));
            Assert.True(player.Hand.Remove(2));
            player.Resolve(2);
            player.Hand.RemoveAll(id => id > 2 + lands);
            // Hexproof prevents a targeted draw chain but not the untargeted activation.
            var guardian = Read("Guardian", "You have hexproof.", rules);
            foreach (var opponent in game.Seats.Skip(1))
            {
                opponent.Player.Board.Add(new GoldfishPlayer.Permanent(guardian, -1, -1, false, false, 2));
            }
            responding = game;
            player.Policy.Activate();
            Assert.True(observed);
            Assert.Equal(lands - expected + 1, player.Hand.Count);
            Assert.Equal(40, game.Seats[0].Life);
            Assert.All(game.Seats.Skip(1), opponent => Assert.Equal(39, opponent.Life));
        }, watcher, outlet);
    }

    [Theory]
    [InlineData(3, 2, false)]
    [InlineData(3, 3, true)]
    [InlineData(4, 2, true)]
    [InlineData(4, 3, true)]
    public void Surveil_ReshufflerOnTop_KeepsItEvenWithAnInstantBelow(int grave, int count, bool hasLand)
    {
        var rules = LocalRules(WatchRule);
        var watcher = Read(Watcher, Entry + "\n" + Target, rules);
        var reshuffler = Read("Ulamog, the Infinite Gyre", GoldfishGraveyardShuffleTests.Printed, rules);
        Assert.True(reshuffler.ShufflesGraveyard);
        var instant = Blank with { Types = CardType.Instant };
        var player = OpenForSurveil(rules, watcher, Blank, reshuffler, hasLand ? Land : instant, instant);
        for (int id = 1; id <= grave; id++)
        {
            player.DiscardCard(id);
        }

        player.SurveilThenDraw(count, 2);
        Assert.Contains(8, player.Hand);
        Assert.Contains(9, player.Graveyard);
        Assert.Equal(grave + count - 1, player.Graveyard.Count);
        Assert.Equal(hasLand || grave >= 4, player.HasDescend(4));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Descend_MixedThresholds_PursuesHigherThresholdButKeepsDrawForActiveLowerPayoff(bool four, bool eight)
    {
        var rules = LocalRules(WatchRule);
        var watcher = Read(Watcher, Entry + "\n" + Target, rules);
        var revenant = Read(Revenant, PrintedEntry + "\n" + PrintedTarget, rules);
        var player = OpenForSurveil(rules, watcher, revenant, Land, Land);
        if (four)
        {
            Deploy(5);
        }
        if (eight)
        {
            Deploy(6);
        }

        // A live higher payoff takes precedence over a lower threshold only in the deck.
        Assert.Equal(eight && !four ? 8 : 4, player.DescendShortfall);
        for (int id = 1; id <= 4; id++)
        {
            player.DiscardCard(id);
        }

        Assert.Equal(eight ? 4 : 0, player.NextDescendShortfall());
        Assert.Equal(4, player.DescendShortfall);
        int before = player.Hand.Count;
        player.SurveilThenDraw(2, 2);
        Assert.Equal(before + (four ? 1 : 0), player.Hand.Count);
        Assert.Equal(four ? 5 : 6, player.Graveyard.Count);

        void Deploy(int id)
        {
            Assert.True(player.Hand.Remove(id));
            player.Board.Add(new GoldfishPlayer.Permanent(player.Card(id), id, -1, false, false, 2));
        }
    }

    private static GoldfishPlayer OpenForSurveil(GoldfishCardRules rules, GoldfishCard lower, GoldfishCard higher,
        params GoldfishCard[] top)
    {
        var deck = Deck([Blank], [Land, Land, Land, Land, lower, higher, Blank, .. top]) with { CardRules = rules };
        var player = new GoldfishGame(deck, null, 1, 0, new GoldfishStatistics(),
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }).Player!;
        player.Open();
        return player;
    }

    private static GoldfishCard Read(string name, string text, GoldfishCardRules rules)
    {
        var data = Card(name, "Creature", text, "{2}{B}{B}", 4) with { Power = "2", Toughness = "2" };
        var (_, library) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = data, Quantity = 1 }], rules);
        return Assert.Single(library);
    }

    private static void Run(GoldfishCard source, GoldfishCardRules rules, GoldfishStackPilot? pilot, Action<TableGame> check,
        params GoldfishCard[] opening)
    {
        var owner = Deck([source], [.. opening, .. Enumerable.Repeat(Land, 20)]) with { CardRules = rules };
        var game = new TableGame([owner, Deck([Blank], []), Deck([Blank], []), Deck([Blank], [])], 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true }, stackPilot: pilot);
        bool ran = false;
        game.Run(default, _ =>
        {
            if (game.Turn == 1)
            {
                check(game);
                ran = true;
            }
        });
        Assert.True(ran);
    }
}
