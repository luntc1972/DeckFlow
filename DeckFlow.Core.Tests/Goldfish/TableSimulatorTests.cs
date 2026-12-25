using System.Text.Json;
using DeckFlow.Core.Goldfish;
using Xunit;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Verifies deck positions, stream isolation and the table simulator contract.</summary>
public sealed class TableSimulatorTests
{
    private static readonly TableOptions Options = new() { Games = 100, Seed = 7 };

    /// <summary>Shuffled seat order preserves trigger ownership, target choice and report position.</summary>
    [Fact]
    public void ControllerTargetAndReportUseDeckPositions()
    {
        TableGame game = Scripted();
        var drain = new Effect(EffectKind.TargetOpponentLifeLoss, Trigger.TurnStart, 4) { GainLifeLost = true };
        AddCreature(game.Seats[2], Creature("Seat two upkeep", 1, drain));
        AddCreature(game.Seats[3], Creature("Seat three threat", 9));

        game.Run(default, active =>
        {
            if (game.Turn == 1)
            {
                Assert.Equal(2, active.Position);
                Assert.Equal(new[] { 40d, 40d, 44d, 36d }, game.Seats.Select(seat => seat.Life).ToArray());
            }
        });

        GoldfishCard commander = Creature("Seat two drain commander", 1, new Effect(EffectKind.OpponentLifeLoss, Trigger.Resolution, 40)) with
        {
            CastingCost = new Cost { Generic = 2 },
            ManaValue = 2,
        };
        TableReport report = TableSimulator.Run(Create(commander), Options);

        Assert.Equal(100, report.Games);
        Assert.Equal(new[] { 0, 0, 100, 0 }, report.Seats.Select(seat => seat.Wins).ToArray());
        Assert.Equal(100, report.Seats[2].DrainWins);
        Assert.Equal(1d, report.Seats[2].WinRate);
        Assert.Equal(0d, report.NoResultShare);
        Assert.Equal(2d, report.MedianFinalRound);
        Assert.Equal(2d, report.Seats[2].MedianWinTurn);
        foreach (int position in new[] { 0, 1, 3 })
        {
            Assert.Equal(new TableLoss(TableLossCause.Drain, 2, 100), Assert.Single(report.Seats[position].Losses));
        }
    }

    /// <summary>One deck's extra choices leave the order, libraries and choices of the others identical.</summary>
    [Fact]
    public void ExtraChoicesDoNotPerturbOtherStreams()
    {
        var baseline = Snapshot(0);
        var perturbed = Snapshot(37);

        Assert.Equal(baseline.Order, perturbed.Order);
        for (int deck = 0; deck < TableGame.SeatCount; deck++)
        {
            Assert.Equal(60, baseline.Libraries[deck].Length);
            Assert.Equal(baseline.Libraries[deck], perturbed.Libraries[deck]);
            if (deck != 2)
            {
                Assert.Equal(baseline.Choices[deck], perturbed.Choices[deck]);
            }
        }
    }

    /// <summary>Rejects both too few and too many decks.</summary>
    [Theory]
    [InlineData(3)]
    [InlineData(5)]
    public void RequiresFourDecks(int count)
    {
        GoldfishDeck deck = Create()[0];
        var error = Assert.Throws<ArgumentException>(() => TableSimulator.Run(Enumerable.Repeat(deck, count).ToArray(), Options));
        Assert.Equal("decks", error.ParamName);
    }

    /// <summary>Rejects game counts outside the one-deck limits.</summary>
    [Theory]
    [InlineData(99)]
    [InlineData(20_001)]
    public void RequiresSupportedGameCount(int count)
    {
        var error = Assert.Throws<ArgumentOutOfRangeException>(() => TableSimulator.Run(Create(), Options with { Games = count }));
        Assert.Equal("options", error.ParamName);
    }

    /// <summary>Honors the cancellation token before starting games.</summary>
    [Fact]
    public void HonorsCancellation()
    {
        var token = new CancellationToken(canceled: true);
        var error = Assert.Throws<OperationCanceledException>(() => TableSimulator.Run(Create(), Options, token));
        Assert.Equal(token, error.CancellationToken);
    }

    /// <summary>Repeats the complete report and records all stalled games at round twenty.</summary>
    [Fact]
    public void SameSeedProducesEqualReportAtRoundCap()
    {
        TableReport first = TableSimulator.Run(Create(), Options);
        TableReport second = TableSimulator.Run(Create(), Options);

        Assert.Equal(JsonSerializer.Serialize(first), JsonSerializer.Serialize(second));
        Assert.Equal(1d, first.NoResultShare);
        Assert.Equal(20d, first.MedianFinalRound);
        Assert.All(first.Seats, seat =>
        {
            Assert.Equal(0, seat.Wins);
            Assert.Null(seat.MedianWinTurn);
            Assert.Empty(seat.Losses);
        });
        Assert.Contains("25% is an even share.", first.Notes);
        Assert.Contains("The run does not separate decks 1 and 2 because their intervals overlap.", first.Notes);
    }

    private static (int[] Order, string[][] Libraries, int[][] Choices) Snapshot(int extraChoices)
    {
        var game = new TableGame(Create(), Options.Seed, 9, script: new GoldfishScript { KeepOpeningHand = true });
        var libraries = new string[TableGame.SeatCount][];
        var choices = new int[TableGame.SeatCount][];

        game.Run(default, _ =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            for (int i = 0; i < extraChoices; i++)
            {
                game.Seats[2].Player.PolicyRandom.Next();
            }

            foreach (TableGame.Seat seat in game.Seats)
            {
                seat.Player.Draw(53);
                libraries[seat.Position] = seat.Player.Hand.Select(id => seat.Player.Card(id).Name).ToArray();
                choices[seat.Position] = Enumerable.Range(0, 8).Select(sample => seat.Player.PolicyRandom.Next()).ToArray();
            }
        });

        return (game.Order, libraries, choices);
    }
}
