using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;
using Xunit;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishStackPoisonTests
{
    [Theory]
    [InlineData(EffectKind.PoisonEachOpponent)]
    [InlineData(EffectKind.Proliferate)]
    public void Run_LastOpponentsReachTenPoison_EndsBeforeAnotherTurn(EffectKind effect)
    {
        var spell = Spell("Final counter", 0) with
        {
            Effects = [new Effect(effect, Trigger.Resolution, 1)],
        };
        var decks = Create();
        decks[0] = Deck([Blank], [spell]);
        var pilot = new GoldfishStackPilot { UseCardModels = true };
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        foreach (var opponent in game.Seats.Skip(1))
        {
            opponent.Poison = 9;
        }

        game.Run(default, active =>
        {
            if (game.Turn == 1)
            {
                active.Player.Cast(1, free: true);
                Assert.All(game.Seats.Skip(1), opponent => Assert.Equal(10, opponent.Poison));
            }
        });

        Assert.Equal(1, game.Turn);
        Assert.Same(game.Seats[0], game.Winner);
        Assert.Equal(TableLossCause.Poison, game.WinCause);
        Assert.All(game.Seats.Skip(1), opponent =>
        {
            Assert.Equal(10, opponent.Poison);
            Assert.Equal(0, opponent.Loss?.ResponsibleSeat);
        });
        Assert.True(game.Usable);
        Assert.Equal(0, pilot.LegacyDispatchAttempts);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Resolve_LethalPoisonAndLifeLoss_SettlesTogether(bool casterLoses)
    {
        var pilot = new GoldfishStackPilot { UseCardModels = true };
        var game = new TableGame(Create(), 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true }, stackPilot: pilot);
        game.Run(default, active =>
        {
            Assert.Equal(1, game.Turn);
            var driver = active.Player.Driver;
            driver.PoisonOpponents(10);
            driver.ResolvePoisonOutcome();
            Assert.All(game.Seats, seat => Assert.Null(seat.Loss));
            Assert.False(game.Finished);
            if (casterLoses)
            {
                driver.ChangeLife(-active.Life, checkForLoss: true);
            }
            pilot.FinishModelAction();
        });

        Assert.True(game.Finished);
        Assert.Equal(casterLoses ? null : game.Seats[0], game.Winner);
        Assert.Equal(casterLoses ? 0 : 1, game.Seats.Count(seat => seat.Loss is null));
    }
}
