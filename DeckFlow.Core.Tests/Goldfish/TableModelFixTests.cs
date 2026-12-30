using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishModelFixTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Regression tests for four-deck goldfish games and reports.</summary>
public sealed class TableModelFixTests
{
    internal static GoldfishCard TurnCounter => Approximate(
        Spell("Turn counter", 0) with { IsPermanent = true },
        new Effect(EffectKind.Investigate, Trigger.TurnStart, 0)
        {
            Approximation = new(0, GoldfishApproximationInput.TurnsInPlay, 1, 1, null, null),
        });

    /// <summary>Only the permanent's controller advances its turn-start amount.</summary>
    [Fact]
    public void TableTurnStartCountsOwnerTurnsSinceEntry()
    {
        var game = TableAnswerTestDecks.Game(TableTestDecks.Create(TurnCounter));
        var produced = new List<int>();
        int lastClueCount = 0;
        game.Run(default, seat =>
        {
            if (seat.Position != 2)
            {
                return;
            }

            if (game.Round == 1)
            {
                Assert.True(seat.Player.Cast(0));
            }
            else if (game.Round <= 4)
            {
                produced.Add(seat.Player.Clues - lastClueCount);
                lastClueCount = seat.Player.Clues;
            }
        });

        Assert.Equal(new[] { 1, 2, 3 }, produced);
    }

    /// <summary>Ordinary entry and attacking copies both count from their controller's turn.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LaterSeatTurnStartCountsOwnerTurnsSinceEntry(bool copyAttacking)
    {
        var game = new TableGame(TableTestDecks.Create(TurnCounter), 7, 0, [0, 2, 3, 1],
            new GoldfishScript { KeepOpeningHand = true });
        var produced = new List<int>();
        int lastClueCount = 0;
        game.Run(default, seat =>
        {
            if (seat.Position != 2)
            {
                return;
            }

            if (game.Round == 1)
            {
                Assert.True(seat.Player.Cast(0));
                if (copyAttacking)
                {
                    var original = Assert.Single(seat.Player.Board, permanent => permanent.Id == 0);
                    seat.Player.CopyAttacking(original);
                    seat.Player.RemoveFromBoard(original);
                }
            }
            else if (game.Round <= 4)
            {
                produced.Add(seat.Player.Clues - lastClueCount);
                lastClueCount = seat.Player.Clues;
            }
        });

        Assert.Equal(new[] { 1, 2, 3 }, produced);
    }

    /// <summary>Favor notes compare the share of cards the simulator plays.</summary>
    [Theory]
    [InlineData(6, 4, 10, 0, false)]
    [InlineData(5, 0, 5, 5, true)]
    public void FavorNoteIncludesSimplifiedCoverage(
        int firstExact, int firstSimplified, int otherExact, int otherSimplified, bool expectFavor)
    {
        var report = CoverageReport(firstExact, firstSimplified, otherExact, otherSimplified);
        var favorNotes = report.Notes.Where(note => note.Contains("the result favors", StringComparison.Ordinal));

        if (expectFavor)
        {
            string note = Assert.Single(favorNotes);
            Assert.Matches("the result favors Deck [234] because", note);
        }
        else
        {
            Assert.Empty(favorNotes);
        }
    }

    /// <summary>The existing favor note is preserved for decks with only exact readings.</summary>
    [Fact]
    public void ExactOnlyFavorNoteKeepsItsWording()
    {
        var report = CoverageReport(5, 0, 10, 0);

        Assert.Contains("Deck 2 (Other) is 100.0% read and Deck 1 (First) is 50.0% read, so the result favors " +
            "Deck 2 because cards the simulator cannot read do nothing, and --ai-brief lists the cards to read.", report.Notes);
    }

    /// <summary>Two opponent casts in one round drain their own casters after each cast resolves.</summary>
    [Fact]
    public void OpponentCastDrainFollowsBothCastersThroughTheQueue()
    {
        var game = DrainGame(Trigger.OpponentCastsSpell);
        var afterCasts = new List<double[]>();
        game.Run(default, seat =>
        {
            if (game.Round != 1 || seat.Position is not (0 or 3))
            {
                return;
            }

            double[] beforeCast = Lives(game);
            using (seat.Player.Driver.DeferCastTriggers())
            {
                Assert.True(seat.Player.Cast(0));
                Assert.Equal(beforeCast, Lives(game));
            }

            afterCasts.Add(Lives(game));
        });

        Assert.Collection(afterCasts,
            first => Assert.Equal(new[] { 37d, 40d, 43d, 40d }, first),
            second => Assert.Equal(new[] { 37d, 40d, 46d, 37d }, second));
    }

    /// <summary>A deferred opponent-cast reaction does not drain an eliminated caster.</summary>
    [Fact]
    public void DeferredOpponentCastDrainIgnoresEliminatedCaster()
    {
        var game = DrainGame(Trigger.OpponentCastsSpell);
        double[]? afterCast = null;
        game.Run(default, seat =>
        {
            if (game.Round != 1 || seat.Position != 0)
            {
                return;
            }

            using (seat.Player.Driver.DeferCastTriggers())
            {
                Assert.True(seat.Player.Cast(0));
                game.ApplyLifeBatch([new(0, -40, 0, TableLossCause.OwnLifePayment)]);
                Assert.NotNull(seat.Loss);
            }

            afterCast = Lives(game);
        });

        Assert.NotNull(afterCast);
        Assert.Equal(new[] { 0d, 40d, 40d, 40d }, afterCast);
    }

    /// <summary>A drain from another trigger still selects the highest-threat opponent.</summary>
    [Fact]
    public void OtherSingleTargetDrainStillTargetsHighestThreat()
    {
        var game = DrainGame(Trigger.TurnStart);
        double[]? afterTrigger = null;
        game.Run(default, seat =>
        {
            if (seat.Position == 2)
            {
                if (game.Round == 1)
                {
                    seat.Player.Resolve(0);
                }
                else if (game.Round == 2)
                {
                    afterTrigger = Lives(game);
                }
            }
        });

        Assert.NotNull(afterTrigger);
        Assert.Equal(new[] { 40d, 37d, 43d, 40d }, afterTrigger);
    }

    /// <summary>Counterspell text describes mana payments with cost reductions.</summary>
    [Fact]
    public void CounterspellReportDescribesCostReductions()
    {
        var report = TableSimulator.Run(TableTestDecks.Create(), new TableOptions { Games = 100, Seed = 42 });
        string line = Assert.Single(GoldfishTableReportText.Format(report).Split('\n')
            .Select(line => line.TrimEnd('\r')), line => line.StartsWith("Counterspells are cast", StringComparison.Ordinal));

        Assert.Equal("Counterspells are cast for mana, with any cost reductions. " +
            "Only card text covered by the simulator or AI readings is played.", line);
    }

    /// <summary>The lower drain scenario loses and the upper drain scenario wins.</summary>
    [Fact]
    public void TableReportsLowAndHighScenariosInOrder()
    {
        var decks = TableTestDecks.Create(Approximate(
            Spell("Drain commander", 0) with { IsPermanent = true },
            new Effect(EffectKind.OpponentLifeLoss, Trigger.TurnStart, 5)
            {
                Approximation = new(5, null, 0, 1, 0, 10),
            }));

        var report = TableSimulator.Run(decks, new TableOptions { Games = 100, Seed = 42 });

        Assert.Equal(new GoldfishScenarios(0, 1), report.Seats[2].Scenarios);
    }

    /// <summary>Each seat gets an independent sequence of approximation rolls.</summary>
    [Fact]
    public void TableSeatsUseDistinctApproximationSeeds()
    {
        var game = TableTestDecks.Scripted();
        var approximation = new GoldfishApproximation(1, null, 0, 0.5m, null, null);
        string[] rolls = game.Seats.Select(seat => string.Concat(Enumerable.Range(0, 32)
            .Select(_ => seat.Player.ResolveAmount(approximation, null)))).ToArray();

        Assert.Equal(4, rolls.Distinct().Count());
    }

    /// <summary>Targetless removal leaves a castable spell available even when the removal sorts first.</summary>
    [Fact]
    public void ApproximateRemovalWithoutTargetDoesNotBlockAnotherCast()
    {
        var rider = new Effect(EffectKind.LifeGain, Trigger.Resolution, 1)
        {
            Approximation = new(1, null, 0, 1, null, null),
        };
        var removal = Approximate(Spell("A Removal", 1) with
        {
            TableInteraction = new(TableRemoval.Kind.Targeted, TableRemoval.Victims.Creature),
        }, rider);
        var investigate = Approximate(Spell("Z Investigate", 1), rider with { Kind = EffectKind.Investigate });
        var decks = TableTestDecks.Create();
        decks[2] = Deck([Blank], [removal, investigate, Land]);
        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1], new GoldfishScript { KeepOpeningHand = true });

        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            var player = seat.Player;
            player.Hand.Clear();
            player.Hand.Add(1);
            player.Hand.Add(2);
            player.EnterLand(3, false);

            int removalScore = player.Policy.Score(1, removal);
            Assert.Equal(1, player.Policy.Score(2, investigate));
            Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());
            Assert.Equal(0, removalScore);
            Assert.Equal(1, Assert.Single(player.Hand));
            Assert.Equal(1, player.Clues);
        });
    }

    /// <summary>Runs a table report for the decks used to verify model coverage.</summary>
    private static TableReport CoverageReport(int firstExact, int firstSimplified, int otherExact, int otherSimplified)
    {
        var first = CoverageDeck("First", firstExact, firstSimplified);
        var other = CoverageDeck("Other", otherExact, otherSimplified);
        return TableSimulator.Run([first, other, other, other], new TableOptions { Games = 100, Seed = 42 });
    }

    /// <summary>Builds a deck containing the mixture of covered and unread cards for the report.</summary>
    private static GoldfishDeck CoverageDeck(string name, int exact, int simplified)
    {
        var estimate = Approximate(Blank with { Name = "Simplified" },
            new Effect(EffectKind.LifeGain, Trigger.Resolution, 1) { Approximation = new(1, null, 0, 1, null, null) });
        var unread = Blank with { Name = "Unread", Lines = [new("Unread effect.", GoldfishLineStatus.Unread)] };
        return new([Blank with { Name = name }],
            [.. Enumerable.Repeat(Blank, exact - 1), .. Enumerable.Repeat(estimate, simplified),
                .. Enumerable.Repeat(unread, 10 - exact - simplified), .. Enumerable.Repeat(Land, 51)], []);
    }

    /// <summary>Creates a table for scripted drain and life-total changes.</summary>
    private static TableGame DrainGame(Trigger trigger)
    {
        var listener = Approximate(Spell("Drain listener", 0) with { IsPermanent = true },
            new Effect(EffectKind.TargetOpponentLifeLoss, trigger, 3)
            {
                Approximation = new(3, null, 0, 1, null, null),
                GainLifeLost = true,
            });
        var decks = TableTestDecks.Create(listener);
        decks[0] = Deck([Spell("First caster", 0)], []);
        decks[3] = Deck([Spell("Second caster", 0)], []);
        var game = TableAnswerTestDecks.Game(decks);
        if (trigger == Trigger.OpponentCastsSpell)
        {
            game.Seats[2].Player.Resolve(0);
        }

        TableTestDecks.AddCreature(game.Seats[1], TableTestDecks.Creature("Highest threat", 20));
        Assert.Same(game.Seats[1], game.OpponentWithHighestThreat(game.Seats[2]));
        return game;
    }

    /// <summary>Collects the current seat life totals for comparison.</summary>
    private static double[] Lives(TableGame game) => game.Seats.Select(seat => seat.Life).ToArray();
}
