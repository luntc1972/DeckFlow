using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Station spends the tap at activation and checks the original permanents at resolution.</summary>
public sealed class GoldfishStackStationTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Play_ScriptedTable_UsesStackOnlyDuringMainPhase(bool mainPhase)
    {
        bool observed = false;
        Run((pilot, owner, ship, crew) =>
        {
            owner.MainPhase = mainPhase;
            GoldfishStation.Play(owner.Player, beforeCombat: false);

            Assert.Equal(mainPhase, observed);
            Assert.Equal(mainPhase, crew.Tapped);
            Assert.Equal(mainPhase ? 5 : 0, ship.Charge);
            if (mainPhase)
            {
                Assert.Equal(StackOutcome.Resolved, pilot.RootOutcome);
            }
            else
            {
                Assert.Empty(pilot.Trace);
            }
        }, (pilot, _, ship, crew) =>
        {
            observed = true;
            Assert.Equal(1, pilot.Depth);
            Assert.True(crew.Tapped);
            Assert.Equal(0, ship.Charge);
            crew.TemporaryPower = 3;
        });
    }

    [Fact]
    public void Station_NewCrewPaysBeforePriority_UsesChangedPowerAtResolution()
    {
        bool observed = false;
        Run((pilot, owner, ship, crew) =>
        {
            Assert.True(pilot.Station(owner, ship, crew));
            Assert.True(observed);
            Assert.Equal(7, ship.Charge);
            Assert.True(ship.Creature);
            Assert.True(crew.Tapped);
            Assert.Equal(0, owner.Player.SpellsCastThisTurn);
            Assert.Equal(StackOutcome.Resolved, pilot.RootOutcome);
        }, (pilot, owner, ship, crew) =>
        {
            observed = true;
            Assert.True(crew.Tapped);
            Assert.Equal(0, ship.Charge);
            Assert.Equal(1, pilot.Depth);
            var extra = AddCreature(owner, Creature("Another crew", 1));
            Assert.False(pilot.Station(owner, ship, extra));
            Assert.False(extra.Tapped);
            crew.TemporaryPower = 5;
        });
    }

    [Fact]
    public void Station_CrewLeavesAfterBoost_UsesItsFinalBattlefieldPower()
    {
        Run((pilot, owner, ship, crew) =>
        {
            Assert.True(pilot.Station(owner, ship, crew));
            Assert.Equal(6, ship.Charge);
            Assert.False(ship.Creature);
        }, (_, owner, _, crew) =>
        {
            crew.TemporaryPower = 4;
            owner.Player.ReturnToHand(crew);
            crew.TemporaryPower = 0;
            var returned = PutOnBoard(owner, crew.Id);
            returned.TemporaryPower = 9;
        });
    }

    [Fact]
    public void Station_ShipLeavesAndReturns_CostStaysPaidAndReplacementGetsNoCounters()
    {
        Run((pilot, owner, ship, crew) =>
        {
            Assert.True(pilot.Station(owner, ship, crew));
            Assert.True(crew.Tapped);
            Assert.True(ship.Removed);
            Assert.Equal(0, ship.Charge);
            var returned = Assert.Single(owner.Player.Board, permanent => permanent.Id == ship.Id);
            Assert.NotSame(ship, returned);
            Assert.Equal(0, returned.Charge);
            Assert.Equal(StackOutcome.Resolved, pilot.RootOutcome);
        }, (_, owner, ship, _) =>
        {
            owner.Player.ReturnToHand(ship);
            PutOnBoard(owner, ship.Id);
        });
    }

    [Fact]
    public void Station_IllegalTimingOrPermanent_DoesNotPayOrCommit()
    {
        Run((pilot, owner, ship, crew) =>
        {
            var rival = owner.Game.Seats[1];
            var opposing = AddCreature(rival, Creature("Their crew", 2));
            var secondShip = AddCreature(rival, ship.Card);
            rival.MainPhase = true;
            Assert.False(pilot.Station(rival, secondShip, opposing));
            Assert.False(pilot.Station(owner, ship, opposing));
            Assert.False(pilot.Station(owner, secondShip, crew));
            Assert.False(pilot.Station(owner, crew, ship));
            owner.MainPhase = false;
            Assert.False(pilot.Station(owner, ship, crew));
            owner.MainPhase = true;
            crew.Tapped = true;
            Assert.False(pilot.Station(owner, ship, crew));
            crew.Tapped = false;
            ship.Charge = 7;
            Assert.False(pilot.Station(owner, ship, ship));
            Assert.False(ship.Tapped);
            Assert.False(opposing.Tapped);
            owner.Player.ReturnToHand(ship);
            Assert.False(pilot.Station(owner, ship, crew));
            Assert.False(crew.Tapped);
            Assert.Empty(pilot.Trace);
        });
    }

    [Fact]
    public void Station_CrewUsesTriplePower_AddsTripleCharge()
    {
        Run((pilot, owner, ship, _) =>
        {
            var specialist = AddCreature(owner, Creature("Specialist", 2) with { StationMultiplier = 3 });
            Assert.True(pilot.Station(owner, ship, specialist));
            Assert.True(specialist.Tapped);
            Assert.Equal(6, ship.Charge);
        });
    }

    [Fact]
    public void Station_ZeroPowerCreature_TapsWithoutAddingCharge()
    {
        Run((pilot, owner, ship, crew) =>
        {
            crew.TemporaryPower = -2;
            Assert.True(pilot.Station(owner, ship, crew));
            Assert.True(crew.Tapped);
            Assert.Equal(0, ship.Charge);
        });
    }

    [Fact]
    public void Station_SpellCounterAndBudgetLimit_RejectBeforeSpending()
    {
        var pilot = new GoldfishStackPilot(new StackAnswer(1, 1, 1)) { ActionLimit = 1, RecordTrace = true };
        var deck = Deck([Blank], [SpockCardModelTests.Seriema, Creature("Crew", 3), Creature("Extra", 1)]);
        var rival = Deck([Blank], [TableAnswerTestDecks.Interaction("Counter target spell."), TableAnswerTestDecks.Island]);
        var game = new TableGame([deck, rival, Deck([Blank], []), Deck([Blank], [])], 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        game.Run(CancellationToken.None, active =>
        {
            var ship = PutOnBoard(active, 1);
            var crew = PutOnBoard(active, 2);
            var extra = PutOnBoard(active, 3);
            var responder = game.Seats[1];
            Assert.True(responder.Player.Hand.Remove(2));
            responder.Player.EnterLand(2, forceTapped: false);

            Assert.True(pilot.Station(active, ship, crew));
            Assert.True(crew.Tapped);
            Assert.Equal(3, ship.Charge);
            Assert.Equal(0, pilot.UnusedAnswers);
            Assert.Equal(0, responder.CounterspellsUsed);
            Assert.Contains(1, responder.Player.Hand);
            Assert.False(Assert.Single(responder.Player.Board).Tapped);

            Assert.False(pilot.Station(active, ship, extra));
            Assert.Equal(StackExit.Stopped, pilot.Exit);
            Assert.Equal(StackOutcome.Stopped, pilot.RootOutcome);
            Assert.False(extra.Tapped);
            Assert.Equal(3, ship.Charge);
            Assert.Equal(0, pilot.LegacyDispatchAttempts);
        });
        Assert.False(game.Usable);
    }

    private static void Run(Action<GoldfishStackPilot, TableGame.Seat, Permanent, Permanent> test,
        Action<GoldfishStackPilot, TableGame.Seat, Permanent, Permanent>? beforeResolution = null)
    {
        Action? response = null;
        var pilot = new GoldfishStackPilot
        {
            RecordTrace = true,
            BeforePriority = seat =>
            {
                if (seat == 1)
                {
                    var action = response;
                    response = null;
                    action?.Invoke();
                }
            },
        };
        var activeDeck = Deck([Blank], [SpockCardModelTests.Seriema, Creature("Crew", 2)]);
        GoldfishDeck[] decks = [activeDeck, Deck([Blank], []), Deck([Blank], []), Deck([Blank], [])];
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        game.Run(CancellationToken.None, active =>
        {
            if (game.Turn == 1)
            {
                var ship = PutOnBoard(active, 1);
                var crew = PutOnBoard(active, 2);
                response = () => beforeResolution?.Invoke(pilot, active, ship, crew);
                test(pilot, active, ship, crew);
                Assert.Equal(0, pilot.Depth);
                Assert.Equal(0, pilot.LegacyDispatchAttempts);
            }
        });
    }

    // Start with the board in place so the ship's printed search is independent of this test.
    private static Permanent PutOnBoard(TableGame.Seat owner, int id)
    {
        Assert.True(owner.Player.Hand.Remove(id));
        var card = owner.Player.Card(id);
        var permanent = new Permanent(card, id, owner.Game.Turn, false, false, card.Power);
        owner.Player.Board.Add(permanent);
        return permanent;
    }
}
