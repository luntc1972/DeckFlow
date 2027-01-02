using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableAnswerTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Checks the end step after a departure and counter placement during a Saga's first main phase.</summary>
public sealed class GoldfishEndStepDepartureTests
{
    private static GoldfishCard Listener => Profile(Card("Lasting Tarfire", "Enchantment",
        "At the beginning of each end step, if you put a counter on a creature this turn, this enchantment deals 2 damage to each opponent.",
        "{1}{R}", 2)).Library[0];

    /// <summary>A departure before or during the end step still gives surviving listeners exactly one trigger.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Run_ActiveDeparture_TriggersRivalEndStepOnce(bool stack, bool duringEndStep)
    {
        var game = CreateGame(stack, 1, Body("Recipient", 2, 2));
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            var owner = game.Seats[1].Player;
            DeployListener(owner);
            Assert.True(owner.Hand.Remove(2));
            owner.Resolve(2);
            GoldfishEffects.AddPowerCounters(owner, Assert.Single(owner.Board, piece => piece.Creature), 1);
            active.Life = 2;
            if (duringEndStep)
            {
                active.Player.PlayOwnTurn();
            }
            else if (game.StackPilot is { } pilot)
            {
                pilot.AdvanceTurnAction(() => active.Player.Driver.ChangeLife(-2, checkForLoss: true));
            }
            else
            {
                active.Player.Driver.ChangeLife(-2, checkForLoss: true);
            }
        });

        Assert.NotNull(game.Seats[0].Loss);
        Assert.Equal(40, game.Seats[1].Life);
        Assert.Equal(38, game.Seats[2].Life);
        Assert.Equal(38, game.Seats[3].Life);
        Assert.Null(game.StackPilot?.StopReason);
    }

    /// <summary>The second lore counter counts only if the Saga is a creature when it is placed.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void PlayOwnTurn_AddingLoreToAnimatedSaga_QualifiesForEndStep(bool stack, bool animated)
    {
        var game = CreateGame(stack, 0, Land with { Name = "Urza's Saga", LandMana = new Mana(ManaColor.Colorless, 1) });
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var player = active.Player;
            DeployListener(player);
            Assert.True(player.Hand.Remove(2));
            player.EnterLand(2);
            var saga = Assert.Single(player.Board, piece => piece.Land);
            Assert.Equal(1, saga.Saga?.Lore);
            if (animated)
            {
                saga.AnimatedBasePower = 2;
            }
            active.Player.PlayOwnTurn();
            Assert.Equal(2, saga.Saga?.Lore);
        });

        Assert.Equal(animated ? 38 : 40, game.Seats[2].Life);
        Assert.Null(game.StackPilot?.StopReason);
    }

    private static void DeployListener(GoldfishPlayer player)
    {
        Assert.True(player.Hand.Remove(1));
        player.Resolve(1);
    }

    private static TableGame CreateGame(bool stack, int owner, GoldfishCard piece)
    {
        var decks = TableTestDecks.Create();
        decks[owner] = Deck([Blank], [Listener, piece]);
        var pilot = stack ? new GoldfishStackPilot { UseCardModels = true } : null;
        return new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
    }
}
