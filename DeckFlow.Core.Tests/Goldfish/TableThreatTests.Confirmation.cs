using System.Text.Json;
using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Verifies paired threat confirmation and its control runs.</summary>
public sealed partial class TableThreatTests
{
    private const string OwnCard = "Race the drain";
    private static readonly TableThreatSettings SmallRun = new(DiscoveryGames: 512, ConfirmationPairs: 256, Workers: 4);

    /// <summary>A fast own card goes with better results against the confirmed drain.</summary>
    [Fact]
    public void ConfirmsPlantedThreatAndListsPlantedOwnCard()
    {
        var report = TableSimulator.Run(RacingPod(simplified: true), new TableOptions { Games = 100, Seed = Seed, Threats = true },
            SmallRun, default);

        var opposing = Assert.Single(Assert.IsAssignableFrom<IReadOnlyList<TableThreatSeat>>(report.Threats)[0].Confirmed,
            card => card.CardName == ThreatName);
        Assert.Equal(3, opposing.Owner);
        Assert.True(opposing.Simplified);
        Assert.Equal(256, opposing.PairsUsed);
        Assert.Equal(1d, opposing.OtherWinRate);
        Assert.InRange(opposing.EarlyWinRate, 0.05, 0.5);
        var own = Assert.Single(opposing.OwnCards);
        Assert.Equal(OwnCard, own.CardName);
        Assert.True(own.Simplified);
        Assert.InRange(own.Difference, 0.8, 1);
        Assert.InRange(own.Margin, 0, 0.15);
        Assert.InRange(own.EarlyWinRate, 0.8, 1);
        Assert.Equal(0d, own.OtherWinRate);
    }

    /// <summary>The affected deck's early cards are the same after both placements.</summary>
    [Fact]
    public void PairedPlacementsHaveTheSameOwnEarlyCards()
    {
        GoldfishDeck[] decks = RacingPod();
        int usable = 0;
        for (int number = 50_000_000; number < 50_000_032; number++)
        {
            var present = new TableGame(decks, Seed, number, placement: new(2, ThreatName, true));
            var absent = new TableGame(decks, Seed, number, placement: new(2, ThreatName, false));
            var earlyPresent = new SortedSet<int>();
            var earlyAbsent = new SortedSet<int>();
            present.Run(default, recordEarly: (seat, id) =>
            {
                if (seat.Position == 0)
                {
                    earlyPresent.Add(id);
                }
            });
            absent.Run(default, recordEarly: (seat, id) =>
            {
                if (seat.Position == 0)
                {
                    earlyAbsent.Add(id);
                }
            });
            Assert.Equal(present.Usable, absent.Usable);
            Assert.Equal(earlyPresent.ToArray(), earlyAbsent.ToArray());
            usable += present.Usable ? 1 : 0;
        }

        Assert.InRange(usable, 1, 32);
    }

    /// <summary>Known paired outcomes verify both effects, both sample errors, and the plain win rates.</summary>
    [Fact]
    public void PairedEffectsMatchHandWorkedResults()
    {
        var finder = new TableThreatFinder(RacingPod());
        var threat = new TableThreatFinder.Threat(0, 2, ThreatName, 0, 0, 0, 0, 0, 0);
        var rows = new byte[100 * TableThreatPairs.RowSize];
        for (int row = 0; row < 100; row++)
        {
            int? present = row is < 20 or (>= 30 and < 40) or >= 90 ? 0 : null;
            int? absent = row >= 20 ? 0 : null;
            int offset = row * TableThreatPairs.RowSize;
            rows[offset] = TableThreatPairs.Encode(present, absent);
            rows[offset + 1] = row < 40 ? (byte)1 : (byte)0;
        }

        var pairs = new TableThreatPairs();
        pairs.Add(rows);
        var confirmed = Assert.IsType<TableConfirmedThreat>(finder.Confirm(threat, pairs, default));

        Assert.Equal(0.4, confirmed.Loss, 12);
        Assert.Equal(1.96 * Math.Sqrt(0.64 / 99), confirmed.Margin, 12);
        Assert.Equal(0.4, confirmed.EarlyWinRate, 12);
        Assert.Equal(0.8, confirmed.OtherWinRate, 12);
        var own = Assert.Single(confirmed.OwnCards);
        Assert.Equal(OwnCard, own.CardName);
        Assert.Equal(13d / 12, own.Difference, 12);
        Assert.Equal(1.96 * Math.Sqrt(0.6875 / 39 + (5d / 36) / 59), own.Margin, 12);
        Assert.Equal(0.75, own.EarlyWinRate, 12);
        Assert.Equal(1d / 6, own.OtherWinRate, 12);
    }

    /// <summary>Changing the worker count preserves the complete report, including paired measurements.</summary>
    [Fact]
    public void FullThreatReportIsIndependentOfWorkerCount()
    {
        var decks = RacingPod();
        var options = new TableOptions { Games = 100, Seed = Seed, Threats = true };
        var serial = TableSimulator.Run(decks, options, SmallRun with { Workers = 1 }, default);
        var parallel = TableSimulator.Run(decks, options, SmallRun, default);
        Assert.NotEmpty(Assert.IsAssignableFrom<IReadOnlyList<TableThreatSeat>>(serial.Threats)[0].Confirmed);
        Assert.Equal(JsonSerializer.Serialize(serial), JsonSerializer.Serialize(parallel));
    }

    /// <summary>An exhausted range is reported separately from a failed confirmation.</summary>
    [Fact]
    public void ExhaustedRangeReportsNotEnoughGames()
    {
        var report = TableSimulator.Run(RacingPod(), new TableOptions { Games = 100, Seed = Seed, Threats = true },
            SmallRun with { ConfirmationRange = 1 }, default);

        var seat = Assert.IsAssignableFrom<IReadOnlyList<TableThreatSeat>>(report.Threats)[0];
        Assert.Empty(seat.Confirmed);
        Assert.Equal(0, seat.Dropped);
        Assert.Equal(1, seat.NotEnoughGames);
        Assert.Contains("Not enough games to check", GoldfishTableReportText.Format(report));
    }

    /// <summary>Pair recording honors the cancellation token.</summary>
    [Fact]
    public void ConfirmationObservesCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var finder = new TableThreatFinder(RacingPod());
        var threat = new TableThreatFinder.Threat(0, 2, ThreatName, 0, 0, 0, 0, 0, 0);
        Assert.ThrowsAny<OperationCanceledException>(() =>
            finder.RecordPairs(threat, Seed, SmallRun.ConfirmationFirstGame, SmallRun, cancellation.Token));
    }

    /// <summary>Twenty paired shuffles list at most three own cards across three fixed threats per seat.</summary>
    [Fact]
    public void ShuffledOwnCardControlStaysBelowLimit()
    {
        string[] names = ["First card", "Second card", "Third card"];
        var decks = Create().Select(deck => new GoldfishDeck(deck.Commanders,
            [.. names.Select(name => Drain(name, 1)), .. deck.Library.Skip(3)], [])).ToArray();
        var finder = new TableThreatFinder(decks);
        int listed = 0;
        for (int seat = 0; seat < decks.Length; seat++)
        {
            for (int card = 0; card < names.Length; card++)
            {
                var threat = new TableThreatFinder.Threat(seat, (seat + 1) % decks.Length, names[card], 0, 0, 0, 0, 0, 0);
                var pairs = FixedControlPairs(threat.Seat, 1000 + seat * names.Length + card);
                foreach (int seed in Enumerable.Range(100, 20))
                {
                    var (total, early) = finder.CountPairs(threat.Seat, pairs, default, seed);
                    listed += finder.OwnCards(threat.Seat, total, early).Count;
                }
            }
        }

        Assert.InRange(listed, 0, 3);
    }

    /// <summary>Constructs known paired outcome rows for threat confirmation controls.</summary>
    private static TableThreatPairs FixedControlPairs(int seat, int seed)
    {
        const int count = 256;
        var random = new Random(seed);
        var rows = new byte[count * TableThreatPairs.RowSize];
        for (int row = 0; row < count; row++)
        {
            int offset = row * TableThreatPairs.RowSize;
            rows[offset] = TableThreatPairs.Encode(row % 3 == 0 ? seat : null, row % 5 != 0 ? seat : null);
            for (int id = 1; id <= 3; id++)
            {
                rows[offset + id] = random.Next(4) == 0 ? (byte)id : (byte)0;
            }
        }

        var pairs = new TableThreatPairs();
        pairs.Add(rows);
        return pairs;
    }

    /// <summary>Builds a pod whose competing decks provide a repeatable threat-confirmation scenario.</summary>
    private static GoldfishDeck[] RacingPod(bool simplified = false)
    {
        var decks = Create();
        var own = Drain(OwnCard, 1);
        var opposing = Drain(ThreatName, 6);
        if (simplified)
        {
            GoldfishOracleLine line = new("Estimated drain.", GoldfishLineStatus.Approximate);
            own = own with { Lines = [line] };
            opposing = opposing with { Lines = [line] };
        }

        decks[0] = new GoldfishDeck([Drain("Slow drain", 7)], [own, .. decks[0].Library.Skip(1)], []);
        decks[2] = new GoldfishDeck(decks[2].Commanders, [opposing, .. decks[2].Library.Skip(1)], []);
        return decks;
    }
}
