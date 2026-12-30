using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using DeckFlow.Core.Goldfish;
using Xunit;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Verifies deck positions, stream isolation and the table simulator contract.</summary>
public sealed class TableSimulatorTests
{
    private static readonly TableOptions Options = new() { Games = 100, Seed = 7 };

    /// <summary>Checks that the aggregated report describes each deck's modeled finishes and answers.</summary>
    [Fact]
    public void Run_FinishAndAnswers_ReportsModeledDeckCapabilities()
    {
        GoldfishDeck profile = GoldfishCardProfilerTests.Profile(
            GoldfishCardProfilerTests.Card("Ominous Seas", "Enchantment",
                "Whenever you draw a card, put a foreshadow counter on this enchantment.\n" +
                "Remove eight foreshadow counters from this enchantment: Create an 8/8 blue Kraken creature token.\n" +
                "Cycling {2}", "{1}{U}", 2),
            GoldfishCardProfilerTests.Card("River's Rebuke", "Sorcery",
                "Return all nonland permanents target player controls to their owner's hand.", "{4}{U}{U}", 6),
            GoldfishCardProfilerTests.Card("Negate", "Instant", "Counter target noncreature spell.", "{1}{U}", 2),
            GoldfishCardProfilerTests.Card("Heroic Intervention", "Instant",
                "Permanents you control gain hexproof and indestructible until end of turn.", "{1}{G}", 2),
            GoldfishCardProfilerTests.Card("Ability Counter", "Instant", "Counter target activated ability.", "{U}", 1),
            GoldfishCardProfilerTests.Card("Repeating Bounce", "Creature — Horror",
                "Whenever you cast a spell, return target nonland permanent to its owner's hand.", "{5}{U}{U}", 7));
        GoldfishDeck[] decks = Create();
        decks[0] = new GoldfishDeck(profile.Commanders, profile.Library,
            [new(["Ominous Seas", "River's Rebuke"]), new(["Ominous Seas", "Absent piece"])]);

        TableDeckExplanation explanation = Assert.IsType<TableDeckExplanation>(TableSimulator.Run(decks, Options).Seats[0].Explanation);

        TableDeckExplanation.FinishCard finish = Assert.Single(explanation.FinishCards);
        Assert.Equal("Ominous Seas", finish.Name);
        Assert.Equal(["8/8 Kraken tokens for 8 foreshadow counters"], finish.Contributions);
        Assert.Equal(GoldfishCardStatus.Full, finish.ReadingStatus);
        Assert.Equal(["Ominous Seas", "River's Rebuke"], Assert.Single(explanation.ComboLines));
        Assert.Contains(new TableDeckExplanation.InteractionCard("River's Rebuke", "one opponent's board bounce", true),
            explanation.InteractionCards);
        Assert.Contains(new TableDeckExplanation.InteractionCard("Negate", "counterspell", true), explanation.InteractionCards);
        Assert.Contains(new TableDeckExplanation.InteractionCard("Heroic Intervention", "protect permanents from removal", true),
            explanation.InteractionCards);
        Assert.Contains(new TableDeckExplanation.InteractionCard("Ability Counter", "counterspell", false), explanation.InteractionCards);
        Assert.Contains(new TableDeckExplanation.InteractionCard("Repeating Bounce", "targeted removal", false), explanation.InteractionCards);
    }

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

    /// <summary>The last seat standing after the other seats run out of cards has a reported win method.</summary>
    [Fact]
    public void WinMethodsAccountForEmptyLibraryWins()
    {
        GoldfishCard drawer = Creature("Heavy drawer", 0, new Effect(EffectKind.Draw, Trigger.TurnStart, 10)) with
        {
            CastingCost = new Cost { Generic = 1 },
            ManaValue = 1,
        };
        GoldfishDeck[] decks = Create();
        foreach (int position in new[] { 0, 1, 3 })
        {
            decks[position] = new GoldfishDeck([drawer], decks[position].Library, []);
        }

        TableReport report = TableSimulator.Run(decks, Options);

        Assert.Equal(100, report.Seats[2].OutlastedWins);
        AssertWinMethodsAccountForWins(report);
    }

    /// <summary>Combat wins are included in the reported win methods.</summary>
    [Fact]
    public void WinMethodsAccountForCombatWins()
    {
        GoldfishCard commander = Creature("Seat two combat commander", 40) with
        {
            CastingCost = new Cost { Generic = 2 },
            ManaValue = 2,
        };
        TableReport report = TableSimulator.Run(Create(commander), Options);

        Assert.True(report.Seats.Sum(seat => seat.CombatWins) > 0);
        AssertWinMethodsAccountForWins(report);
    }

    /// <summary>One deck's extra choices leave the order, libraries and choices of the others identical.</summary>
    [Fact]
    public void ExtraChoicesDoNotPerturbOtherStreams()
    {
        var baseline = Snapshot(0);
        var perturbed = Snapshot(37);

        Assert.Equal(baseline.Order, perturbed.Order);
        for (int deck = 0; deck < TableSimulator.SeatCount; deck++)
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

    /// <summary>Scenario workers preserve seeded wins and base-equivalent amounts.</summary>
    [Fact]
    public void ScenarioWinsMatchAcrossWorkerCounts()
    {
        var estimate = new Effect(EffectKind.LifeGain, Trigger.Resolution, 1)
        {
            Approximation = new GoldfishApproximation(1, null, 0, 0.5m, 1, 1),
        };
        GoldfishCard commander = Creature("Seat two drain commander", 1,
            new Effect(EffectKind.OpponentLifeLoss, Trigger.Resolution, 40), estimate) with
        {
            CastingCost = new Cost { Generic = 2 },
            ManaValue = 2,
            Lines = [new GoldfishOracleLine("Estimated life gain.", GoldfishLineStatus.Approximate)],
        };
        GoldfishDeck[] decks = Create(commander);
        TableOptions options = Options with { Games = 512 };
        TableReport serial = TableSimulator.Run(decks, options, new TableThreatSettings(Workers: 1), CancellationToken.None);
        TableReport parallel = TableSimulator.Run(decks, options, new TableThreatSettings(Workers: 4), CancellationToken.None);

        Assert.Equal(JsonSerializer.Serialize(serial), JsonSerializer.Serialize(parallel));
        Assert.Equal(new[] { 0, 0, 512, 0 }, parallel.Seats.Select(seat => seat.Wins).ToArray());
        Assert.All(parallel.Seats, seat =>
        {
            var scenarios = Assert.IsType<GoldfishScenarios>(seat.Scenarios);
            Assert.Equal(seat.WinRate, scenarios.LowWinRate);
            Assert.Equal(seat.WinRate, scenarios.HighWinRate);
        });
    }

    /// <summary>Verifies that the reported win-method counts account for the seat's wins.</summary>
    private static void AssertWinMethodsAccountForWins(TableReport report)
    {
        Assert.Contains(report.Seats, seat => seat.Wins > 0);
        int[] winsByMethod = GoldfishTableReportText.Format(report).Split('\n')
            .Where(line => line.StartsWith("Wins by method: ", StringComparison.Ordinal))
            .Select(line => Regex.Matches(line, "[0-9]+").Sum(count => int.Parse(count.Value, CultureInfo.InvariantCulture)))
            .ToArray();

        Assert.Equal(report.Seats.Select(seat => seat.Wins).ToArray(), winsByMethod);
    }

    /// <summary>Captures the simulated report values compared by deterministic tests.</summary>
    private static (int[] Order, string[][] Libraries, int[][] Choices) Snapshot(int extraChoices)
    {
        var game = new TableGame(Create(), Options.Seed, 9, script: new GoldfishScript { KeepOpeningHand = true });
        var libraries = new string[TableSimulator.SeatCount][];
        var choices = new int[TableSimulator.SeatCount][];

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
