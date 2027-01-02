using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Manabase;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.SpockCardModelTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Tests opposing searches and draws against actual library operations.</summary>
public sealed class GoldfishOpponentObservationTests
{
    private const string SearchLine = "Whenever an opponent searches their library, you gain 1 life and draw a card.";
    private const string SecondLine = "Whenever an opponent draws their second card each turn, you create a Treasure token.";
    private static GoldfishCard Archivist => Read("Archivist of Oghma", "Creature — Halfling Cleric", "Flash\n" + SearchLine);
    private static GoldfishCard Splendor => Read("Gleaming Splendor", "Enchantment",
        SecondLine + "\n{2}{W}: Two target players each draw a card.");

    [Fact]
    public void Shuffle_MainPhaseWithoutSearch_DoesNotTriggerArchivist()
    {
        var (owner, rival, _) = Open(Archivist);
        Deploy(owner, 1);
        rival.MainPhase = true;
        rival.Player.Shuffle();
        Assert.Equal(40, owner.Life);
        Assert.Equal(6, owner.Player.Hand.Count);
    }

    [Fact]
    public void Resolve_SearchOutsideMainWithNoMatch_TriggersEachArchivistOnce()
    {
        var (owner, rival, _) = Open(Archivist, Archivist);
        Deploy(owner, 1);
        Deploy(owner, 2);
        Assert.False(rival.MainPhase);
        Deploy(rival, 1);
        Assert.Equal(6, rival.Player.Hand.Count);
        Assert.Equal(42, owner.Life);
        Assert.Equal(7, owner.Player.Hand.Count);
    }

    [Fact]
    public void Resolve_ArchivistDrawCompletesBeforeLethalLifeGainTrigger()
    {
        var drain = Creature("Drain", 1, new GoldfishCard.Effect(
            GoldfishCard.EffectKind.OpponentLifeLoss, GoldfishCard.Trigger.LifeGained, 40));
        var (owner, rival, _) = Open(Archivist, drain);
        Deploy(owner, 1);
        Deploy(owner, 2);

        Deploy(rival, 1);

        Assert.Same(owner, owner.Game.Winner);
        Assert.Equal(6, owner.Player.Hand.Count);
    }

    [Fact]
    public void WarpPermanent_MainPhaseShuffle_DoesNotTriggerArchivist()
    {
        var (owner, rival, _) = Open(Archivist);
        Deploy(owner, 1);
        Deploy(rival, 4);
        rival.MainPhase = true;
        var removal = GoldfishRemovalProfileTests.Read("Chaos Warp", GoldfishRemovalProfileTests.Shuffle).TableInteraction;
        new TableRemoval.Target(rival, Assert.Single(rival.Player.Board), removal, owner).Resolve();
        Assert.Equal(40, owner.Life);
        Assert.Equal(6, owner.Player.Hand.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Resolve_Beseech_SearchesEvenOnEmptyLibrary(bool empty)
    {
        var (owner, rival, _) = Open(Archivist);
        Deploy(owner, 1);
        while (empty && rival.Player.Library.Length > 0)
        {
            rival.Player.SetAside(0);
        }
        Assert.NotNull(rival.Player.Card(3).Search);
        Deploy(rival, 3);
        Assert.Equal(41, owner.Life);
        Assert.Equal(7, owner.Player.Hand.Count);
        Assert.Equal(empty ? 6 : 7, rival.Player.Hand.Count);
    }

    [Fact]
    public void Resolve_LookAtTopAndOwnSearch_DoNotTriggerArchivist()
    {
        var (owner, rival, _) = Open(Archivist, Seriema);
        Deploy(owner, 1);
        owner.MainPhase = true;
        rival.MainPhase = true;
        Deploy(owner, 2);
        Deploy(rival, 2);
        Assert.Equal(40, owner.Life);
        Assert.Equal(5, owner.Player.Hand.Count);
    }

    [Fact]
    public void Draw_OpeningAndOwnCards_DoNotCountTowardOpposingSecondDraw()
    {
        var game = CreateTable(Splendor, Splendor);
        var owner = game.Seats[2];
        var rival = game.Seats[0];
        owner.Player.Open();
        Deploy(owner, 1);
        Deploy(owner, 2);
        owner.Player.Draw(2);
        rival.Player.Open();
        rival.Player.Draw(1);
        Assert.Equal(0, owner.Player.TokenCount(GoldfishTokenType.Treasure));

        rival.Player.Draw(3);
        Assert.Equal(2, owner.Player.TokenCount(GoldfishTokenType.Treasure));
        rival.Player.Draw(1);
        Assert.Equal(2, owner.Player.TokenCount(GoldfishTokenType.Treasure));
    }

    [Fact]
    public void Draw_ListenerAfterSecondDraw_OnlyObservesOtherEligibleOpponent()
    {
        var (owner, rival, other) = Open(Splendor);
        rival.Player.Draw(2);
        Deploy(owner, 1);
        rival.Player.Draw(1);
        Assert.Equal(0, owner.Player.TokenCount(GoldfishTokenType.Treasure));

        other.Player.Draw(3);
        Assert.Equal(1, owner.Player.TokenCount(GoldfishTokenType.Treasure));
    }

    [Fact]
    public void Draw_LastReservationsGoToOriginalListenersBeforeNestedDraws()
    {
        const string line = "Whenever an opponent draws their second card each turn, draw two cards.";
        var rules = LocalRules($$"""
            {"card":"Reader","note":"Draw two.","rules":[
              {"line":"{{line}}","when":"opponentDrawsSecondCard","do":[
                {"action":"draw","count":2,"choice":"required"}]}]}
            """);
        var reader = Read("Reader", "Creature", line, rules);
        var decks = Create();
        var splendor = Splendor;
        decks[0] = Deck([Blank], [splendor, reader]);
        decks[1] = decks[2] = Deck([Blank], [splendor]);
        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1], new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        foreach (var seat in game.Seats)
        {
            seat.Player.Open();
        }
        var first = game.Seats[0];
        var drawer = game.Seats[1];
        var last = game.Seats[2];
        // Leave two reservations for Reader and the last opponent's Splendor.
        for (int i = 0; i < GoldfishTriggerQueue.Limit - 2; i++)
        {
            first.Player.Board.Add(new GoldfishPlayer.Permanent(splendor, 1, 0, false, false, i + 1));
        }
        Deploy(first, 2);
        Deploy(drawer, 1);
        Deploy(last, 1);

        drawer.Player.Draw(2);

        Assert.Equal(8, first.Player.Hand.Count);
        Assert.Equal(1, last.Player.TokenCount(GoldfishTokenType.Treasure));
        Assert.Equal(0, drawer.Player.TokenCount(GoldfishTokenType.Treasure));
    }

    [Fact]
    public void Draw_OpponentOutsideOwnTurn_CountResetsOnEachTableTurn()
    {
        var game = CreateTable(Splendor);
        var owner = game.Seats[2];
        var rival = game.Seats[3];
        int turns = 0;
        game.Run(CancellationToken.None, active =>
        {
            if (turns >= 2 || active == rival)
            {
                return;
            }
            if (turns == 0)
            {
                Deploy(owner, 1);
            }
            rival.Player.Draw(1);
            Assert.Equal(turns, owner.Player.TokenCount(GoldfishTokenType.Treasure));
            rival.Player.Draw(1);
            turns++;
            Assert.Equal(turns, owner.Player.TokenCount(GoldfishTokenType.Treasure));
        });
        Assert.Equal(2, turns);
    }

    [Theory]
    [InlineData("opponentSearchesLibrary")]
    [InlineData("opponentDrawsSecondCard")]
    public void Load_DrawBeforeAnotherAction_RejectsUnsupportedTiming(string when)
    {
        var error = Assert.Throws<InvalidDataException>(() => LocalRules($$"""
            {"card":"Watcher","note":"Draw then gain.","rules":[
              {"line":"Draw a card, then gain 1 life.","when":"{{when}}","do":[
                {"action":"draw","count":1,"choice":"required"},{"action":"gainLife","count":1,"choice":"required"}]}]}
            """));
        Assert.Contains("draw must be the last action", error.Message);
    }

    [Fact]
    public void Resolve_LocalRulesWithoutNativeModels_RespondToSearchAndDraw()
    {
        var rules = LocalRules($$"""
            {"card":"Watcher","note":"Watch opponents.","rules":[
              {"line":"{{SearchLine}}","when":"opponentSearchesLibrary","do":[
                {"action":"gainLife","count":1,"choice":"required"},{"action":"draw","count":1,"choice":"required"}]},
              {"line":"{{SecondLine}}","when":"opponentDrawsSecondCard","do":[
                {"action":"createToken","token":"treasure","count":1}]}]}
            """);
        var watcher = Read("Watcher", "Creature", SearchLine + "\n" + SecondLine, rules);
        var (owner, rival, _) = Open(watcher);
        Deploy(owner, 1);
        Deploy(rival, 1);
        rival.Player.Draw(2);

        Assert.Equal(41, owner.Life);
        Assert.Equal(7, owner.Player.Hand.Count);
        Assert.Equal(1, owner.Player.TokenCount(GoldfishTokenType.Treasure));
    }

    [Fact]
    public void Resolve_DisabledCatalogEntries_DoNotFallBackToNames()
    {
        var rules = LocalRules("""{"card":"Archivist of Oghma","enabled":false}""",
            """{"card":"Gleaming Splendor","enabled":false}""");
        var (owner, rival, _) = Open(Read("Archivist of Oghma", "Creature", SearchLine, rules),
            Read("Gleaming Splendor", "Enchantment", SecondLine, rules));
        Deploy(owner, 1);
        Deploy(owner, 2);
        rival.MainPhase = true;
        Deploy(rival, 1);
        rival.Player.Draw(2);

        Assert.Equal(40, owner.Life);
        Assert.Equal(5, owner.Player.Hand.Count);
        Assert.Equal(0, owner.Player.TokenCount(GoldfishTokenType.Treasure));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Draw_EliminatedSeat_DoesNotEmitNewDrawEvents(bool stack)
    {
        var decks = Create();
        decks[1] = Deck([Blank], [Splendor]);
        var pilot = stack ? new GoldfishStackPilot { UseCardModels = true } : null;
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        game.Run(default, _ =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            var drawer = game.Seats[2];
            var observer = game.Seats[1];
            Deploy(observer, 1);
            drawer.Loss = new TableLoss(TableLossCause.Drain, 0, 1);

            drawer.Player.Draw(2);
            pilot?.FinishModelAction();

            Assert.Equal(0, observer.Player.TokenCount(GoldfishTokenType.Treasure));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Draw_NestedDrawBeforeLibraryLoss_TriggersOpposingSecondDrawOnce(bool stack)
    {
        var wizard = Blank with { Name = "Wizard Class", IsPermanent = true };
        var listener = Creature("Counter listener", 2) with
        {
            Effects = [new GoldfishCard.Effect(GoldfishCard.EffectKind.Draw, GoldfishCard.Trigger.SelfCountersAdded, 2)],
        };
        var decks = Create();
        decks[0] = Deck([Blank], [wizard, listener, .. Enumerable.Repeat(TableAnswerTestDecks.Island, 8)]);
        decks[1] = Deck([Blank], [Splendor]);
        var pilot = stack ? new GoldfishStackPilot { UseCardModels = true } : null;
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        var drawer = game.Seats[0];
        var player = drawer.Player;
        game.Run(default, _ =>
        {
            if (game.Turn == 1)
            {
                Deploy(drawer, 1);
                for (int id = 3; id <= 10; id++)
                {
                    player.EnterLand(id);
                }
                player.Policy.Activate();
                Assert.Equal(0, player.Mana.Available);
                return;
            }
            if (game.Turn != 2)
            {
                return;
            }

            Deploy(drawer, 2);
            Deploy(game.Seats[1], 1);
            player.MillFromTop(player.Library.Length - 2);
            int before = player.Hand.Count;

            player.Draw(1);
            pilot?.FinishModelAction();

            Assert.Equal(TableLossCause.EmptyLibrary, drawer.Loss?.Cause);
            Assert.Equal(before + 2, player.Hand.Count);
            var body = Assert.Single(player.Board, piece => piece.Id == 2);
            if (!stack)
            {
                // The legacy queue had already eliminated the drawer before the nested dispatch.
                Assert.Equal(1, body.PowerCounters);
            }

            int counters = body.PowerCounters;
            player.Draw(1);
            pilot?.FinishModelAction();
            Assert.Equal(counters, body.PowerCounters);
            Assert.Equal(1, game.Seats[1].Player.TokenCount(GoldfishTokenType.Treasure));
        });
    }

    private static GoldfishCardRules LocalRules(params string[] files)
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            for (int i = 0; i < files.Length; i++)
            {
                File.WriteAllText(Path.Combine(folder.FullName, $"{i}.json"), files[i]);
            }
            return GoldfishCardRules.Load(folder.FullName);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private static GoldfishCard Read(string name, string type, string text, GoldfishCardRules? rules = null)
    {
        var deck = GoldfishCardProfiler.Profile([
            new DeckCardEntry { Card = Card("Captain", "Legendary Creature", ""), Quantity = 1, IsCommander = true },
            new DeckCardEntry { Card = Card(name, type, text, "{1}{W}", 2), Quantity = 1 },
            new DeckCardEntry { Card = Card("Filler", "Artifact", ""), Quantity = 59 },
        ], cardRules: rules);
        return deck.Library.Single(card => card.Name == name);
    }

    private static void Deploy(TableGame.Seat seat, int id)
    {
        Assert.True(seat.Player.Hand.Remove(id));
        seat.Player.Resolve(id);
    }

    private static (TableGame.Seat Owner, TableGame.Seat Rival, TableGame.Seat Other) Open(params GoldfishCard[] cards)
    {
        var game = CreateTable(cards);
        foreach (var seat in game.Seats)
        {
            seat.Player.Open();
        }
        return (game.Seats[2], game.Seats[0], game.Seats[3]);
    }

    private static TableGame CreateTable(params GoldfishCard[] cards)
    {
        var decks = Create();
        decks[2] = Deck([Blank], cards);
        decks[0] = Deck([Blank], [Seriema, Rutherford, GoldfishCounselCostTests.ReadBeseech(), Creature("Bear", 2)]);
        decks[3] = decks[0];
        return new TableGame(decks, 7, 0, [2, 0, 3, 1], new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
    }
}
