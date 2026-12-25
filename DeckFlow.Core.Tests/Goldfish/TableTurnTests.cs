using DeckFlow.Core.Goldfish;
using Xunit;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Verifies turn ownership and the lifetime of off-turn effects.</summary>
public sealed class TableTurnTests
{
    /// <summary>Tokens made for both neighbors become ready on their controller's next turn.</summary>
    [Fact]
    public void OffTurnTokensAreReadyOnBothNeighborsNextTurns()
    {
        TableGame game = Scripted();
        var tokens = new Dictionary<int, GoldfishPlayer.Permanent>();
        int checkedTurns = 0;

        game.Run(default, active =>
        {
            if (game.Turn == 2)
            {
                Assert.Equal(0, active.Position);
                foreach (int neighbor in new[] { 2, 3 })
                {
                    TableGame.Seat controller = game.Seats[neighbor];
                    AddCreature(controller, Creature($"Token maker {neighbor}", 1, new Effect(EffectKind.Tokens, Trigger.OpponentLifeLost, 1, 4)));
                }

                active.Player.Driver.ChangeLife(-1, checkForLoss: true);

                foreach (int neighbor in new[] { 2, 3 })
                {
                    GoldfishPlayer player = game.Seats[neighbor].Player;
                    GoldfishPlayer.Permanent token = player.Board[1];
                    Assert.Equal(4, token.Power);
                    Assert.Equal(2, token.Entered);
                    Assert.False(player.Ready(token));
                    tokens[neighbor] = token;
                }
            }

            if (game.Turn is 3 or 5)
            {
                Assert.Equal(game.Turn == 3 ? 3 : 2, active.Position);
                Assert.True(active.Player.Ready(tokens[active.Position]));
                checkedTurns++;
            }
        });

        Assert.Equal(2, checkedTurns);
    }

    /// <summary>A temporary buff on an inactive seat expires before the next seat starts.</summary>
    [Fact]
    public void OffTurnBuffExpiresAtEndOfThatTableTurn()
    {
        TableGame game = Scripted();
        TableGame.Seat controller = game.Seats[0];
        var buff = new Effect(EffectKind.TeamPump, Trigger.OpponentLifeLost, 3, UntilEndOfTurn: true);
        GoldfishPlayer.Permanent permanent = AddCreature(controller, Creature("Off-turn pump", 2, buff));
        var powers = new List<int>();

        game.Run(default, active =>
        {
            if (game.Turn == 1)
            {
                Assert.Equal(2, active.Position);
                active.Player.Driver.ChangeLife(-1, checkForLoss: true);
                powers.Add(GoldfishEffects.Power(controller.Player, permanent));
            }

            if (game.Turn == 2)
            {
                Assert.Equal(0, active.Position);
                powers.Add(GoldfishEffects.Power(controller.Player, permanent));
            }
        });

        Assert.Equal(new[] { 5, 2 }, powers);
    }

    /// <summary>Second-draw counting resets each table turn, even for an inactive seat.</summary>
    [Fact]
    public void DrawCounterResetsOnOtherSeatsTurns()
    {
        TableGame game = Scripted();
        TableGame.Seat controller = game.Seats[1];
        var effect = new Effect(EffectKind.Investigate, Trigger.SecondCardDrawn, 1);
        AddCreature(controller, Creature("Second draw listener", 1, effect));
        var clues = new List<int>();

        game.Run(default, active =>
        {
            if (game.Turn <= 3)
            {
                Assert.NotEqual(controller.Position, active.Position);
                controller.Player.Draw(game.Turn == 2 ? 1 : 2);
                clues.Add(controller.Player.Clues);
            }
        });

        Assert.Equal(new[] { 1, 1, 2 }, clues);
    }

    /// <summary>The allocation limit is shared by controllers and renews on the next table turn.</summary>
    [Fact]
    public void QueueBudgetCountsAbilitiesAcrossSeatsAndResetsNextTurn()
    {
        TableGame game = Scripted();
        var investigate = new Effect(EffectKind.Investigate, Trigger.OpponentLifeLost, 1);
        foreach (int position in new[] { 0, 3 })
        {
            GoldfishCard listener = Creature($"Listener {position}", 1, investigate);
            for (int i = 0; i < 600; i++)
            {
                AddCreature(game.Seats[position], listener);
            }
        }

        game.Run(default, active =>
        {
            if (game.Turn == 1)
            {
                active.Player.Driver.ChangeLife(-1, checkForLoss: true);
                Assert.Equal(600, game.Seats[0].Player.Clues);
                Assert.Equal(400, game.Seats[3].Player.Clues);
            }

            if (game.Turn == 2)
            {
                active.Player.Driver.ChangeLife(-1, checkForLoss: true);
                Assert.Equal(600, game.Seats[0].Player.Clues);
                Assert.Equal(1_000, game.Seats[3].Player.Clues);
            }
        });
    }
}
