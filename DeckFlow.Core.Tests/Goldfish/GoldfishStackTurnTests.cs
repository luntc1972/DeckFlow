using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableAnswerTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Exercises the ordinary table driver with the internal stack enabled.</summary>
public sealed class GoldfishStackTurnTests
{
    [Fact]
    public void Run_PaidAttacker_WinsThroughOrdinaryCombat()
    {
        var pilot = new GoldfishStackPilot { RecordTrace = true };
        var game = Table(pilot, Deck([Blank], [Island, Body("Giant", 40, 1)]));

        game.Run(default);

        Assert.Same(game.Seats[0], game.Winner);
        Assert.All(game.Seats.Skip(1), seat => Assert.Equal(TableLossCause.Combat, seat.Loss?.Cause));
        Assert.Equal(4, game.Seats[0].OwnTurns);
        Assert.Equal(0, pilot.Depth);
        Assert.Equal(0, pilot.LegacyDispatchAttempts);
    }

    [Fact]
    public void Run_EmptyDraw_EliminatesBeforePlayingLand()
    {
        var pilot = new GoldfishStackPilot();
        var game = Table(pilot, Deck([Blank], [Island]));

        game.Run(default, recordEarly: (seat, id) =>
        {
            // With fixed deck order the final opening preview is the last safe setup point.
            if (seat.Position == 0 && id == PodRules.HandSize + TableGame.EarlyDrawCount)
            {
                seat.Player.MillFromTop(seat.Player.Library.Length);
            }
        });

        Assert.Equal(TableLossCause.EmptyLibrary, game.Seats[0].Loss?.Cause);
        Assert.Equal(1, game.Seats[0].OwnTurns);
        Assert.Empty(game.Seats[0].Player.Board);
        Assert.Equal(20, game.Seats[1].OwnTurns);
        Assert.Equal(0, pilot.LegacyDispatchAttempts);
    }

    [Fact]
    public void Run_LethalDrawTrigger_ResolvesBeforeMainPhase()
    {
        var pilot = new GoldfishStackPilot { RecordTrace = true };
        var sheoldred = Profile(Card("Sheoldred, the Apocalypse", "Legendary Creature — Phyrexian Praetor",
            "Deathtouch\nWhenever you draw a card, you gain 2 life.\nWhenever an opponent draws a card, they lose 2 life.",
            "{1}", 1) with
        { Power = "4", Toughness = "5" }).Library[0];
        var game = Table(pilot, Deck([Blank], [Island, sheoldred]), Deck([Blank], [Island, Body("Giant", 40, 1)]));
        foreach (var opponent in game.Seats.Skip(1))
        {
            opponent.Life = 2;
        }

        game.Run(default);

        Assert.Same(game.Seats[0], game.Winner);
        Assert.Equal(1, game.Round);
        Assert.All(game.Seats.Skip(1), seat => Assert.Equal(0, seat.Life));
        Assert.Equal(0, pilot.LegacyDispatchAttempts);
    }

    [Theory]
    [InlineData(5, true, true)]
    [InlineData(4, true, false)]
    [InlineData(5, false, false)]
    public void Run_OrdinaryCounterPolicy_RespondsOnlyToPayableHighThreat(int cost, bool mana, bool counters)
    {
        var pilot = new GoldfishStackPilot { RecordTrace = true };
        var threat = Deck([Blank], [Body("Giant", 40, cost), Island, Island, Island, Island, Island]);
        var answer = Deck([Blank], [Interaction("Counter target spell."), mana ? Island : Blank]);
        var game = new TableGame([threat, Deck([Blank], []), Deck([Blank], []), answer], 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);

        game.Run(default);

        Assert.Equal(counters ? 1 : 0, game.Seats[3].CounterspellsUsed);
        Assert.Equal(counters ? 1 : 0, game.Seats[0].SpellsCountered);
        Assert.Equal(counters, game.Winner is null);
        Assert.Equal(0, pilot.UnusedAnswers);
        Assert.Equal(0, pilot.LegacyDispatchAttempts);
        Assert.Equal(counters, pilot.Trace.Contains("Commit 2 parent=1 seat=3 card=1 target=1"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(5)]
    public void Run_ScriptedCounterDuringOrdinaryTurn_WaitsForCastAfterDraw(int? turn)
    {
        var pilot = new GoldfishStackPilot(new StackAnswer(3, 1, 1, Turn: turn)) { RecordTrace = true };
        var threat = Deck([Blank], [Body("Giant", 40, 2), Island, Island]);
        var answer = Deck([Blank], [Interaction("Counter target spell."), Island]);
        var game = new TableGame([threat, Deck([Blank], []), Deck([Blank], []), answer], 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);

        game.Run(default);

        Assert.Equal(1, game.Seats[3].CounterspellsUsed);
        Assert.Equal(1, game.Seats[0].SpellsCountered);
        Assert.Equal(0, pilot.UnusedAnswers);
        Assert.DoesNotContain(pilot.Trace, line => line.StartsWith("Reject", StringComparison.Ordinal));
    }

    private static TableGame Table(GoldfishStackPilot pilot, GoldfishDeck first, GoldfishDeck? second = null) =>
        new([first, second ?? Deck([Blank], []), Deck([Blank], []), Deck([Blank], [])], 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
}
