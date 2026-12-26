using DeckFlow.Core.Goldfish;
using Xunit;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Verifies life events, causal paths and elimination.</summary>
public sealed class TableLifeTests
{
    /// <summary>A life loss reaches a third seat, and the chain cannot return to its original ability.</summary>
    [Fact]
    public void ThirdSeatSeesLossAndCrossSeatChainStopsAtOriginalAbility()
    {
        TableGame game = Scripted();
        var a = new Effect(EffectKind.TargetOpponentLifeLoss, Trigger.OpponentLifeLost, 2) { GainLifeLost = true };
        var b = a with { Amount = 3 };
        AddCreature(game.Seats[2], Creature("First payoff", 1, a));
        AddCreature(game.Seats[1], Creature("Second payoff", 1, b));
        AddCreature(game.Seats[3], Creature("Highest threat", 20));

        game.Run(default, _ =>
        {
            if (game.Turn == 1)
            {
                game.ApplyLifeBatch([new(1, -1, 0, TableLossCause.Drain)]);
            }
        });

        Assert.Equal(new[] { 40d, 42d, 42d, 35d }, game.Seats.Select(seat => seat.Life).ToArray());
    }

    /// <summary>Simultaneous zero life eliminates every seat before its triggers or turns can advance the game.</summary>
    [Fact]
    public void AllSeatsAtZeroInOneBatchHaveNoWinner()
    {
        TableGame game = Scripted();
        var played = new List<int>();
        foreach (TableGame.Seat seat in game.Seats)
        {
            var lifesaver = new Effect(EffectKind.LifeGain, Trigger.OpponentLifeLost, 10);
            AddCreature(seat, Creature($"Lifesaver {seat.Position}", 1, lifesaver));
        }

        game.Run(default, active =>
        {
            played.Add(active.Position);
            game.ApplyLifeBatch(
            [
                new(0, -40, 0, TableLossCause.OwnLifePayment),
                new(1, -40, 1, TableLossCause.OwnLifePayment),
                new(2, -40, 2, TableLossCause.OwnLifePayment),
                new(3, -40, 3, TableLossCause.OwnLifePayment),
            ]);
        });

        Assert.True(game.Finished);
        Assert.Null(game.Winner);
        Assert.Equal(1, game.Round);
        Assert.Equal(2, Assert.Single(played));
        Assert.All(game.Seats, seat =>
        {
            Assert.Equal(0d, seat.Life);
            Assert.Equal(new TableLoss(TableLossCause.OwnLifePayment, seat.Position, 1), seat.Loss);
            Assert.Empty(seat.Player.Board);
        });
    }

    /// <summary>A seat eliminated by an empty draw is absent from later turn and target selection.</summary>
    [Fact]
    public void EliminatedSeatTakesNoTurnAndCannotBeTargeted()
    {
        TableGame game = Scripted();
        AddCreature(game.Seats[0], Creature("Former highest threat", 40));
        AddCreature(game.Seats[3], Creature("Living highest threat", 5));
        var firstTurns = new List<int>();

        game.Run(default, active =>
        {
            if (game.Round == 1)
            {
                firstTurns.Add(active.Position);
            }

            if (game.Turn == 1)
            {
                GoldfishPlayer eliminated = game.Seats[0].Player;
                eliminated.Draw(53);
                Assert.Null(game.Seats[0].Loss);
                eliminated.Draw(1);
                active.Player.Drain(new Effect(EffectKind.TargetOpponentLifeLoss, Trigger.Resolution, 3), 3, null);
            }
        });

        Assert.Equal(new[] { 2, 3, 1 }, firstTurns);
        Assert.Equal(60, game.Turn);
        Assert.Equal(20, game.Round);
        Assert.Equal(new TableLoss(TableLossCause.EmptyLibrary, null, 1), game.Seats[0].Loss);
        Assert.Equal(new[] { 40d, 40d, 40d, 37d }, game.Seats.Select(seat => seat.Life).ToArray());
    }

    /// <summary>A seat that decks itself while resolving a spell keeps its cards until its turn finishes.</summary>
    [Fact]
    public void LethalCastStopsFurtherCastsAndDefersCardRemoval()
    {
        GoldfishCard lethal = Creature("Lethal draw", 1, new Effect(EffectKind.Draw, Trigger.Resolution, 60));
        GoldfishCard followup = Creature("Follow-up", 1);
        GoldfishDeck[] decks = Create(lethal);
        decks[2] = new GoldfishDeck([lethal], Enumerable.Repeat(followup, 60).ToArray(), []);
        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1], new GoldfishScript { KeepOpeningHand = true });
        TableGame.Seat caster = game.Seats[2];
        AddCreature(caster, Creature("First permanent", 1));
        AddCreature(caster, Creature("Second permanent", 1));
        AddCreature(caster, Creature("Third permanent", 1));

        game.Run(default, active =>
        {
            if (game.Turn == 1)
            {
                Assert.Same(caster, active);
                active.Player.PlayOwnTurn();

                Assert.Equal(new TableLoss(TableLossCause.EmptyLibrary, null, 1), caster.Loss);
                Assert.Equal(4, caster.Player.Board.Count);
                Assert.Contains(caster.Player.Board, permanent => permanent.Card == lethal);
                Assert.Equal(60, caster.Player.Hand.Count);
            }
            else if (game.Turn == 2)
            {
                Assert.Empty(caster.Player.Board);
                Assert.Empty(caster.Player.Hand);
            }
        });

        Assert.True(game.Turn >= 2);
    }

    /// <summary>Life paid for a spell queues an opponent's trigger until normal resolution.</summary>
    [Fact]
    public void ManaPaymentDefersOpponentLifeLostTrigger()
    {
        TableGame game = Scripted();
        TableGame.Seat listener = game.Seats[0];
        var gain = new Effect(EffectKind.LifeGain, Trigger.OpponentLifeLost, 2);
        AddCreature(listener, Creature("Life listener", 1, gain));

        game.Run(default, active =>
        {
            if (game.Turn == 1)
            {
                Assert.True(active.Player.Mana.Pay(new Cost { Life = 3 }));
                Assert.Equal(37d, active.Life);
                Assert.Equal(40d, listener.Life);

                active.Player.Fire(Trigger.CreatureCast);
                Assert.Equal(42d, listener.Life);
            }
        });
    }

    /// <summary>The remaining seat can die from its own trigger before the table declares a winner.</summary>
    [Fact]
    public void SurvivingTriggerResolvesBeforeFinalOutcome()
    {
        TableGame game = Scripted();
        var backlash = new Effect(EffectKind.LifeLoss, Trigger.OpponentLifeLost, 40);
        AddCreature(game.Seats[2], Creature("Backlash", 1, backlash));

        game.Run(default, active => active.Player.Drain(new Effect(EffectKind.OpponentLifeLoss, Trigger.Resolution, 40), 40, null));

        Assert.Null(game.Winner);
        Assert.Equal(1, game.Turn);
        Assert.Equal(new TableLoss(TableLossCause.OwnLifePayment, 2, 1), game.Seats[2].Loss);
        foreach (int position in new[] { 0, 1, 3 })
        {
            Assert.Equal(new TableLoss(TableLossCause.Drain, 2, 1), game.Seats[position].Loss);
        }
    }
}
