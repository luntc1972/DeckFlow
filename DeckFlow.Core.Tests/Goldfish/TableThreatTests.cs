using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Tests the opening snapshot and first stage of the table threat analysis.</summary>
public sealed partial class TableThreatTests
{
    private const int Seed = 7;
    private const string ThreatName = "Early drain";

    /// <summary>Ordinary table play still produces the established scripted-deck result.</summary>
    [Fact]
    public void OrdinaryTableResultIsUnchanged()
    {
        TableReport report = TableSimulator.Run(Create(Drain("Commander", 2)), new TableOptions { Seed = Seed, Games = 100 });

        Assert.Equal(new[] { 0, 0, 100, 0 }, report.Seats.Select(seat => seat.Wins).ToArray());
        Assert.Equal(2d, report.MedianFinalRound);
        Assert.Equal(0d, report.NoResultShare);
    }

    /// <summary>Both placements preserve card counts, all hands, and the other libraries.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PlacementPreservesCardsAndHands(bool present)
    {
        GoldfishDeck[] decks = MulliganPod();
        var baseline = Opening(new TableGame(decks, Seed, 0, script: Ordered()));
        var placed = Opening(new TableGame(decks, Seed, 0, script: Ordered(), placement: new(0, "Card 20", present)));

        for (int seat = 0; seat < decks.Length; seat++)
        {
            Assert.Equal(baseline.Hands[seat], placed.Hands[seat]);
            Assert.Equal(baseline.Libraries[seat].Order().ToArray(), placed.Libraries[seat].Order().ToArray());
            if (seat != 0)
            {
                Assert.Equal(baseline.Libraries[seat], placed.Libraries[seat]);
            }
        }

        Assert.Equal(baseline.Libraries[0][..2], placed.Libraries[0][..2]);
    }

    /// <summary>Present placement samples all six draws and absent placement uses the lower half.</summary>
    [Fact]
    public void PlacementUsesTheSpecifiedStreamAndRanges()
    {
        GoldfishDeck[] decks = MulliganPod();
        var hits = new int[6];
        for (int index = 0; index < 120; index++)
        {
            var present = new TableGame(decks, Seed, index, script: Ordered(), placement: new(0, "Card 08", true));
            int[] library = Opening(present).Libraries[0];
            int target = Array.IndexOf(library, 8);
            Assert.Equal(PodRules.Stream(Seed, index, 29).Next(49, 55), target);
            hits[target - 49]++;

            var absent = new TableGame(decks, Seed, index, script: Ordered(), placement: new(0, "Card 08", false));
            library = Opening(absent).Libraries[0];
            Assert.Equal(PodRules.Stream(Seed, index, 29).Next(2, 28), Array.IndexOf(library, 8));
            Assert.Equal(new[] { 1, 2 }, library[..2]);
        }

        Assert.All(hits, count => Assert.InRange(count, 5, 40));
    }

    /// <summary>Cards in the final hand or mulligan bottoms make either placement unusable.</summary>
    [Theory]
    [InlineData("Card 01", true)]
    [InlineData("Card 01", false)]
    [InlineData("Card 03", true)]
    [InlineData("Card 03", false)]
    public void UnusablePlacementStopsBeforeRecordingAndTurns(string card, bool present)
    {
        var game = new TableGame(MulliganPod(), Seed, 0, script: Ordered(), placement: new(0, card, present));
        game.Run(default, _ => Assert.Fail("Played a turn."), (_, _) => Assert.Fail("Recorded an unusable game."));

        Assert.False(game.Usable);
        Assert.Equal(0, game.Turn);
        Assert.All(game.Seats, seat => Assert.Equal(5, seat.Player.Hand.Count));
    }

    /// <summary>Excluded names are counted once in order and cannot show up as threats.</summary>
    [Fact]
    public void ExclusionReasonsHaveOneCountPerName()
    {
        GoldfishDeck[] decks = ThreatPod();
        GoldfishCard unread = Drain("Unread", 1) with
        {
            Lines = [new GoldfishOracleLine("Unrecognized instruction.", GoldfishLineStatus.Unread)],
        };
        decks[2] = new GoldfishDeck([unread with { Name = "Commander" }],
            [unread, unread with { Name = "Repeated" }, unread with { Name = "Repeated" },
                .. decks[2].Library.Skip(3)], []);
        var finder = new TableThreatFinder(decks);

        Assert.Equal(new TableThreatExclusions(Unread: 1, Repeated: 1, Commander: 1), finder.Exclusions[2]);
        Assert.Empty(finder.Find(finder.Record(Seed, default, gameCount: 512), default));
    }

    /// <summary>Recording keeps the final five nonlands and the next six draws in draw order.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EarlyCardsExcludeBothMulliganBottoms(bool place)
    {
        GoldfishDeck[] decks = MulliganPod();
        decks[0] = new GoldfishDeck(decks[0].Commanders, [.. decks[0].Library.Take(12),
            Land with { Name = "Card 13" }, .. decks[0].Library.Skip(13)], []);
        var game = new TableGame(decks, Seed, 0, script: Ordered(),
            placement: place ? new(0, "Card 20", true) : null);
        var early = new List<int>();
        game.Run(default, active => EndGame(game, active), (seat, id) =>
        {
            if (seat.Position == 0)
            {
                early.Add(id);
            }
        });

        Assert.Equal(2, game.Seats[0].Player.MulliganBottomCount);
        int[] expected = Enumerable.Range(3, 11).ToArray();
        if (place)
        {
            int destination = PodRules.Stream(Seed, 0, 29).Next(49, 55);
            expected[5 + 54 - destination] = 20;
        }

        Assert.Equal(expected.Where(id => id != 13).ToArray(), early.ToArray());
    }

    /// <summary>A cheap opposing drain spell is flagged against the slower winner.</summary>
    [Fact]
    public void FindsPlantedThreat()
    {
        var finder = new TableThreatFinder(ThreatPod());
        var threat = Assert.Single(finder.Find(finder.Record(Seed, default, gameCount: 1024), default),
            result => result.Seat == 0);

        Assert.Equal((2, ThreatName), (threat.Owner, threat.CardName));
        Assert.Equal(1d, threat.OtherWinRate);
        Assert.InRange(threat.EarlyWinRate, 0, 0.15);
        Assert.True(threat.Cost >= 0.02);
        Assert.True(threat.Cost >= 4 * threat.StandardError);
        Assert.Equal(1024, threat.EarlyGames + threat.OtherGames);
    }

    /// <summary>Win rates and error use both measured group sizes, treating no winner as a loss.</summary>
    [Fact]
    public void ComputesExactRatesFromRecordedOutcomes()
    {
        GoldfishDeck[] decks = ThreatPod();
        (decks[0], decks[2]) = (decks[2], decks[0]);
        var finder = new TableThreatFinder(decks);
        var rows = new byte[600 * TableRecordedGames.RowSize];
        for (int game = 0; game < 600; game++)
        {
            int offset = game * TableRecordedGames.RowSize;
            if (game < 200)
            {
                rows[offset + 1] = 1;
            }

            if (game < 50 || game is >= 200 and < 400)
            {
                rows[offset] = 2;
            }
        }

        var result = Assert.Single(finder.Find(new TableRecordedGames([rows]), default));
        Assert.Equal((1, 0, ThreatName), (result.Seat, result.Owner, result.CardName));
        Assert.Equal((200, 400), (result.EarlyGames, result.OtherGames));
        Assert.Equal((0.25, 0.5, 0.25), (result.EarlyWinRate, result.OtherWinRate, result.Cost));
        Assert.Equal(Math.Sqrt(0.25 * 0.75 / 200 + 0.5 * 0.5 / 400), result.StandardError);
    }

    /// <summary>Twenty fixed winner shuffles reuse one record and flag at most two cards in total.</summary>
    [Fact]
    public void ShuffledWinnerControlStaysBelowLimit()
    {
        var finder = new TableThreatFinder(ThreatPod());
        TableRecordedGames games = finder.Record(Seed, default, gameCount: 1024);

        var planted = Assert.Single(finder.Find(games, default), threat => threat.Seat == 0);
        var pairs = finder.RecordPairs(planted, Seed, SmallRun.ConfirmationFirstGame, SmallRun, default);
        var original = Assert.IsType<TableConfirmedThreat>(finder.Confirm(planted, pairs, default));
        int flagged = 0;
        foreach (int seed in Enumerable.Range(100, 20))
        {
            var found = finder.Find(games, default, shuffleSeed: seed);
            flagged += found.Length;
            foreach (var threat in found)
            {
                Assert.Equal((planted.Seat, planted.Owner, planted.CardName), (threat.Seat, threat.Owner, threat.CardName));
                Assert.IsType<TableConfirmedThreat>(finder.Confirm(threat, pairs, default, shuffleSeed: seed));
            }

            var shuffled = Assert.IsType<TableConfirmedThreat>(finder.Confirm(planted, pairs, default, shuffleSeed: seed));
            Assert.Equal(original.Loss, shuffled.Loss);
            Assert.Equal(original.Margin, shuffled.Margin);
        }

        Assert.InRange(flagged, 0, 2);
    }

    /// <summary>One deck used twice keeps threats separate by owner seat.</summary>
    [Fact]
    public void SameDeckInTwoSeatsKeepsSeparateThreats()
    {
        GoldfishDeck[] decks = ThreatPod();
        decks[3] = decks[2];
        var finder = new TableThreatFinder(decks);

        var threats = finder.Find(finder.Record(Seed, default, gameCount: 1024), default)
            .Where(result => result.Seat == 0).OrderBy(result => result.Owner).ToArray();

        Assert.Equal(new[] { 2, 3 }, threats.Select(threat => threat.Owner).ToArray());
        Assert.All(threats, threat => Assert.Equal(ThreatName, threat.CardName));
    }

    /// <summary>One worker and four workers return the same winners and analysis across chunk boundaries.</summary>
    [Fact]
    public void WorkerCountDoesNotChangeResults()
    {
        var finder = new TableThreatFinder(ThreatPod());
        TableRecordedGames serial = finder.Record(Seed, default, gameCount: 777, workers: 1);
        TableRecordedGames parallel = finder.Record(Seed, default, gameCount: 777, workers: 4);

        Assert.Equal(serial.Winners(default), parallel.Winners(default));
        Assert.Equal(finder.Find(serial, default), finder.Find(parallel, default));
        Assert.Equal(finder.Find(serial, default, shuffleSeed: 123), finder.Find(parallel, default, shuffleSeed: 123));
    }

    /// <summary>A cancellation raised during a chunk stops the runner.</summary>
    [Fact]
    public void RunnerObservesCancellationDuringWork()
    {
        using var cancellation = new CancellationTokenSource();
        var error = Assert.Throws<OperationCanceledException>(() =>
            TableGameRunner.Run(40_000_000, 10_000, 1, cancellation.Token, (_, _, token) =>
            {
                cancellation.Cancel();
                token.ThrowIfCancellationRequested();
                return 0;
            }));

        Assert.Equal(cancellation.Token, error.CancellationToken);
    }

    /// <summary>Builds a pod fixture that exercises card observations across mulligans.</summary>
    private static GoldfishDeck[] MulliganPod() => Enumerable.Range(0, 4).Select(_ => new GoldfishDeck([Blank],
        Enumerable.Range(1, 60).Select(id => Blank with { Name = $"Card {id:D2}", IsModelled = id > 2 }).ToArray(), []))
        .ToArray();

    /// <summary>Creates a table with a known card whose effect can be measured as a threat.</summary>
    private static GoldfishDeck[] ThreatPod()
    {
        GoldfishDeck[] decks = Create();
        decks[0] = new GoldfishDeck([Drain("Slow drain", 6)], decks[0].Library, []);
        decks[2] = new GoldfishDeck(decks[2].Commanders, [Drain(ThreatName, 1), .. decks[2].Library.Skip(1)], []);
        return decks;
    }

    /// <summary>Builds a direct life-loss fixture card for controlled table races.</summary>
    private static GoldfishCard Drain(string name, int cost) =>
        Creature(name, 1, new Effect(EffectKind.OpponentLifeLoss, Trigger.Resolution, 40)) with
        {
            CastingCost = new Cost { Generic = cost },
            ManaValue = cost,
        };

    /// <summary>Creates a deterministic deck in the requested card order.</summary>
    private static GoldfishScript Ordered() => new() { KeepDeckOrder = true };

    /// <summary>Supplies the card placements for a controlled opening hand.</summary>
    private static (int[][] Hands, int[][] Libraries) Opening(TableGame game)
    {
        int[][]? hands = null;
        int[][]? libraries = null;
        game.Run(default, active => EndGame(game, active), (_, _) =>
        {
            if (hands is null)
            {
                hands = game.Seats.Select(seat => seat.Player.Hand.ToArray()).ToArray();
                libraries = game.Seats.Select(seat => seat.Player.Library.ToArray()).ToArray();
            }
        });

        Assert.True(game.Usable);
        return (hands!, libraries!);
    }

    /// <summary>Applies a scripted terminal result to a table used in threat analysis.</summary>
    private static void EndGame(TableGame game, TableGame.Seat active)
    {
        game.ApplyLifeBatch(game.Seats.Where(seat => seat != active)
            .Select(seat => new TableGame.LifeChange(seat.Position, -40, active.Position, TableLossCause.Drain)).ToArray());
    }
}
