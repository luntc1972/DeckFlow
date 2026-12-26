using System.Text.Json;
using DeckFlow.Core.Goldfish;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Checks the player-facing four-deck report against a fixed result.</summary>
public sealed class GoldfishTableReportTextTests
{
    /// <summary>The read-share warning starts at a 15-point gap and precedes the deck results in both formats.</summary>
    [Theory]
    [InlineData(0.70, true)]
    [InlineData(0.701, false)]
    public void ReadShareNoteUsesFifteenPointThreshold(double leastRead, bool expected)
    {
        var seat = new SeatResult(0, 0, 0, 0, null, null, null, 0, [], []);
        var report = new TableReport(100,
        [
            seat with { Position = 1, Name = "First", ReadShare = 0.80 },
            seat with { Position = 2, Name = "Best", ReadShare = 0.85 },
            seat with { Position = 3, Name = "Third", ReadShare = 0.75 },
            seat with { Position = 4, Name = "Least", ReadShare = leastRead },
        ], 1, 20);

        const string note = "Deck 2 (Best) is 85.0% read and Deck 4 (Least) is 70.0% read, so the result favors " +
            "Deck 2 because cards the simulator cannot read do nothing, and --ai-brief lists the cards to read.";
        string text = GoldfishTableReportText.Format(report);
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(report));
        string[] keys = json.RootElement.EnumerateObject().Select(property => property.Name).ToArray();
        string[] notes = json.RootElement.GetProperty(nameof(TableReport.Notes)).EnumerateArray().Select(item => item.GetString()!).ToArray();

        if (expected)
        {
            Assert.Contains(note, notes);
            int noteIndex = text.IndexOf(note, StringComparison.Ordinal);
            Assert.InRange(noteIndex, 0, text.IndexOf("### Deck 1:", StringComparison.Ordinal) - 1);
            Assert.True(Array.IndexOf(keys, nameof(TableReport.Notes)) < Array.IndexOf(keys, nameof(TableReport.Seats)));
        }
        else
        {
            Assert.DoesNotContain(notes, item => item.Contains("--ai-brief", StringComparison.Ordinal));
            Assert.DoesNotContain("--ai-brief", text);
        }
    }

    /// <summary>The report labels decks by seat, explains overlapping intervals, and gives the no-result share.</summary>
    [Fact]
    public void FormatShowsTableSummaryAndSeatDetails()
    {
        var first = new SeatResult(25, .25, .17, .34, 5, 6, 8, 5, [new(TableLossCause.Combo, 2, 10)], ["Unread Spell"])
        {
            Position = 1,
            Name = "First Commander",
            ReadShare = .9,
            ComboWins = .07,
            CombatWins = 10,
            CommanderDamageWins = 3,
            SpellsCountered = .1,
            CounterspellsUsed = .2,
            CommanderRemovals = .3,
            SweepersCast = .4,
            SweepersSuffered = .5,
            CombosStopped = .6,
        };
        var report = new TableReport(100,
        [
            first,
            OtherSeat(2, .2, .38),
            OtherSeat(3, .4, .59),
            OtherSeat(4, 0, .04),
        ], .05, 9)
        { Seed = 42 };

        string[] lines = GoldfishTableReportText.Format(report).ReplaceLineEndings("\n").Split('\n');
        Assert.Equal("## Four-deck goldfish", lines[0]);
        Assert.Equal("Experimental: many cards are only partly simulated, so treat these win rates as rough.", lines[1]);
        Assert.Contains("Games: 100. Seed: 42.", lines);
        Assert.Contains("Games with no result: 5.0%. Median final round: 9.", lines);
        Assert.Contains("25% is an even share.", lines);
        Assert.Equal("The run does not separate decks 1 and 2 because their intervals overlap.",
            Assert.Single(lines, line => line.Contains("intervals overlap", StringComparison.Ordinal)));
        Assert.Contains("### Deck 1: First Commander", lines);
        Assert.Contains("Win rate: 25.0% (25 wins, 95% interval 17.0%–34.0%).", lines);
        Assert.Contains("Median win round: 6 (first and third quartiles: 5, 8).", lines);
        Assert.Contains("Wins by method: 7 combo, 10 combat or poison, 3 commander damage, 5 drain, 0 last deck standing.", lines);
        Assert.Contains("Losses by cause: 10 combo from deck 3.", lines);
        Assert.Contains("Per game: 0.10 spells countered, 0.20 counterspells used, 0.30 commander removals, " +
            "0.40 sweepers cast, 0.50 sweepers suffered, 0.60 combos stopped.", lines);
        Assert.Contains("Nonland cards fully read: 90.0%.", lines);
        Assert.DoesNotContain(lines, line => line.Contains(" approximate", StringComparison.Ordinal));
        string json = System.Text.Json.JsonSerializer.Serialize(report);
        Assert.DoesNotContain("ApproximateCoverage", json, StringComparison.Ordinal);
        Assert.DoesNotContain("Scenarios", json, StringComparison.Ordinal);
        Assert.DoesNotContain(lines, line => line.Contains("Scenarios", StringComparison.Ordinal));
        Assert.Contains("Unread cards: Unread Spell.", lines);

        static SeatResult OtherSeat(int position, double lower, double upper) =>
            new(0, 0, lower, upper, null, null, null, 0, [], []) { Position = position, Name = $"Commander {position}" };
    }
}
