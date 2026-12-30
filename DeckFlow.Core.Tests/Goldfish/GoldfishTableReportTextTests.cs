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
        Assert.Contains("The table applies supported casting restrictions and accounts for deathtouch in combat.", lines);
        Assert.Contains("25% is an even share.", lines);
        Assert.Equal("The run does not separate decks 1 and 2 because their intervals overlap.",
            Assert.Single(lines, line => line.Contains("intervals overlap", StringComparison.Ordinal)));
        Assert.Contains("### Deck 1: First Commander", lines);
        Assert.Contains("Win rate: 25.0% (25 wins, 95% interval 17.0%–34.0%).", lines);
        Assert.Contains("Median win round: 6 (first and third quartiles: 5, 8).", lines);
        Assert.Contains("Wins by method: 7 combo, 10 combat or poison, 3 commander damage, 5 drain, 0 last deck standing.", lines);
        Assert.Contains("Losses by cause: 10 combo from deck 3.", lines);
        Assert.Contains("Per game: 0.10 spells countered, 0.20 counterspells used, 0.30 commander removals, " +
            "0.40 sweepers cast, 0.50 sweepers suffered, 0.60 of this deck's combo attempts stopped by opponents.", lines);
        Assert.Contains("Nonland cards fully read: 90.0%.", lines);
        Assert.DoesNotContain(lines, line => line.Contains(" approximate", StringComparison.Ordinal));
        string json = System.Text.Json.JsonSerializer.Serialize(report);
        Assert.DoesNotContain("ApproximateCoverage", json, StringComparison.Ordinal);
        Assert.DoesNotContain("Scenarios", json, StringComparison.Ordinal);
        Assert.DoesNotContain(lines, line => line.Contains("Scenarios", StringComparison.Ordinal));
        Assert.Contains("Unread cards: Unread Spell.", lines);
        Assert.DoesNotContain(lines, line => line.StartsWith("Plan cards", StringComparison.Ordinal));

        // Builds an opposing seat report for the table text fixture.
        static SeatResult OtherSeat(int position, double lower, double upper) =>
            new(0, 0, lower, upper, null, null, null, 0, [], []) { Position = position, Name = $"Commander {position}" };
    }

    /// <summary>Threat details appear after ordinary text and are absent from ordinary JSON.</summary>
    [Fact]
    public void FormatShowsTotalsAndBoundedExamplesForDeckCapabilities()
    {
        var seat = new SeatResult(0, 0, 0, 0, null, null, null, 0, [], [])
        {
            Position = 1,
            Name = "Draw deck",
            Explanation = new(
            [
                new("Ominous Seas", ["creates attackers"], GoldfishCardStatus.Full),
                new("Minn", ["creates attackers", "puts permanents into play"], GoldfishCardStatus.Partial),
                new("Hullbreaker Horror", [], GoldfishCardStatus.None),
                new("Fourth plan card", ["direct damage"], GoldfishCardStatus.Full),
            ],
            [
                ["First piece", "Second piece", "Third piece", "Fourth piece", "Fifth piece"],
                ["Second combo"],
                ["Third combo"],
                ["Fourth combo"],
            ],
            [
                new("Counterspell", "counterspell", true),
                new("Fourth supported answer", "counterspell", true),
                new("Swords to Plowshares", "removal", true),
                new("River's Rebuke", "sweeper", true),
                new("Cyclonic Rift", "bounce", false),
            ]),
        };
        var report = new TableReport(100, [seat, seat with
        {
            Position = 2,
            Name = "Empty deck",
            Explanation = new([], [], []),
        }], 1, 10);

        string[] lines = GoldfishTableReportText.Format(report).ReplaceLineEndings("\n").Split('\n');

        Assert.Contains("Plan cards (4) include Ominous Seas (creates attackers) · Minn (creates attackers, " +
            "puts permanents into play, partly read) · Hullbreaker Horror (unread).", lines);
        Assert.Contains("Modeled catalog combos (4) include First piece + Second piece + Third piece + " +
            "Fourth piece + 1 more · Second combo · Third combo.", lines);
        Assert.Contains("Playable answers (4) include Counterspell (counterspell) · Swords to Plowshares (removal) · " +
            "River's Rebuke (sweeper).", lines);
        Assert.Contains("Answers outside the model (1) include Cyclonic Rift (bounce).", lines);
        Assert.Contains("Plan cards (0).", lines);
        Assert.Contains("Modeled catalog combos (0).", lines);
        Assert.Contains("Playable answers (0).", lines);
        Assert.Contains("Answers outside the model (0).", lines);
        Assert.DoesNotContain(lines, line => line.Contains("Fourth plan card", StringComparison.Ordinal)
            || line.Contains("Fifth piece", StringComparison.Ordinal)
            || line.Contains("Fourth combo", StringComparison.Ordinal)
            || line.Contains("Fourth supported answer", StringComparison.Ordinal));
    }

    /// <summary>Checks that opting out of threats omits them from both text and JSON.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void ThreatTextAndJsonAreOptional(bool opposingSimplified, bool ownSimplified)
    {
        SeatResult[] seats = Enumerable.Range(1, 4).Select(position =>
            new SeatResult(0, 0, 0, 0, null, null, null, 0, [], [])
            { Position = position, Name = $"Commander {position}" }).ToArray();
        var ordinary = new TableReport(100, seats, 1, 10);
        var none = new TableThreatSeat(0.04, [], 1, 0, new TableThreatExclusions(1, 2, 3));
        var report = ordinary with
        {
            Threats =
            [
                new TableThreatSeat(0.04,
                [
                    new TableConfirmedThreat("Big drain", 3, 0.2, 0.05, 0.15, 0.35, 40,
                        [new TableThreatOwnCard("Quick drain", 0.3, 0.10, 0.55, 0.1) { Simplified = ownSimplified },
                         new TableThreatOwnCard("Slow drain", -0.029, 0.015, 0.523, 0.55)])
                    {
                        Simplified = opposingSimplified,
                    },
                    new TableConfirmedThreat("Small drain", 2, 0.1, 0.04, 0.25, 0.35, 40, []),
                ], 2, 1, new TableThreatExclusions(0, 0, 0)),
                none, none, none,
            ],
        };

        string ordinaryText = GoldfishTableReportText.Format(ordinary);
        Assert.DoesNotContain("Cards that beat", ordinaryText);
        string text = GoldfishTableReportText.Format(report);
        Assert.StartsWith(ordinaryText, text);
        const string firstHeading = "### Cards that beat deck 1 (Commander 1)";
        const string secondHeading = "### Cards that beat deck 2 (Commander 2)";
        const string rareWinNote = "This deck wins too rarely here for such a cost to show.";
        Assert.Contains(firstHeading, text);
        Assert.Contains(secondHeading, text);
        Assert.DoesNotContain(rareWinNote, text[text.IndexOf(firstHeading, StringComparison.Ordinal)..text.IndexOf(secondHeading, StringComparison.Ordinal)]);
        Assert.Contains(rareWinNote, text[text.IndexOf(secondHeading, StringComparison.Ordinal)..]);
        string opposingName = opposingSimplified ? "Big drain (simplified card)" : "Big drain";
        string ownName = ownSimplified ? "Quick drain (simplified card)" : "Quick drain";
        Assert.Contains($"{opposingName} (deck 3, Commander 3) costs 20.0 points of win rate, plus or minus 5.0", text);
        Assert.Contains("15.0% with it early, 35.0% with it late.", text);
        Assert.Contains($"- Games with {ownName} early go with a cost 30.0 points smaller, plus or minus 10.0. Win rate with both cards early: 55.0%.", text);
        Assert.Contains("- Games with Slow drain early go with a cost 2.9 points larger, plus or minus 1.5. Win rate with both cards early: 52.3%.", text);
        Assert.Contains("A card that goes with a larger cost is not a bad card; the opposing card takes more away from those games.", text);
        Assert.Contains("No card of yours clearly stands out.", text);
        Assert.Contains("No opposing card clearly stands out.", text);
        Assert.Contains("1 with no effects the simulator can compare (counterspells included), 2 with more than one copy, 3 listed as commanders.", text);
        Assert.Contains("Of the flagged cards, 5 did not hold up in the fresh games.", text);
        Assert.Contains("A missing name does not prove a card is safe.", text);
        Assert.Contains("A card can also hurt by helping a third player.", text);
        Assert.Contains("Lands are not checked.", text);
        const string simplifiedNote = "Results for simplified cards rest on estimated values.";
        if (opposingSimplified || ownSimplified)
        {
            Assert.Contains($"Lands are not checked.{Environment.NewLine}{simplifiedNote}", text);
        }
        else
        {
            Assert.DoesNotContain(simplifiedNote, text);
            Assert.DoesNotContain("(simplified card)", text);
        }
        Assert.Contains("Early means among the first cards a deck draws: its opening hand or its next six draws. In the comparison games the opposing card is placed in one of those six draws, or below them for late. The list holds for these four decks only.", text);

        using var ordinaryJson = JsonDocument.Parse(JsonSerializer.Serialize(ordinary));
        Assert.False(ordinaryJson.RootElement.TryGetProperty("Threats", out _));
        using var withJson = JsonDocument.Parse(JsonSerializer.Serialize(report));
        var results = withJson.RootElement.GetProperty("Threats");
        var first = results[0];
        Assert.Equal(2, first.GetProperty("Dropped").GetInt32());
        Assert.Equal(1, first.GetProperty("NotEnoughGames").GetInt32());
        var card = first.GetProperty("Confirmed")[0];
        Assert.Equal(0.2, card.GetProperty("Loss").GetDouble());
        Assert.Equal(0.05, card.GetProperty("Margin").GetDouble());
        Assert.Equal(0.15, card.GetProperty("EarlyWinRate").GetDouble());
        Assert.Equal(0.35, card.GetProperty("OtherWinRate").GetDouble());
        Assert.Equal(40, card.GetProperty("PairsUsed").GetInt32());
        var own = card.GetProperty("OwnCards")[0];
        Assert.Equal(opposingSimplified, card.TryGetProperty("Simplified", out var opposingMark));
        Assert.Equal(ownSimplified, own.TryGetProperty("Simplified", out var ownMark));
        if (opposingSimplified)
        {
            Assert.True(opposingMark.GetBoolean());
        }

        if (ownSimplified)
        {
            Assert.True(ownMark.GetBoolean());
        }

        Assert.Equal(0.3, own.GetProperty("Difference").GetDouble());
        Assert.Equal(0.10, own.GetProperty("Margin").GetDouble());
        Assert.Equal(0.55, own.GetProperty("EarlyWinRate").GetDouble());
        Assert.Equal(0.1, own.GetProperty("OtherWinRate").GetDouble());
        Assert.Equal(3, results[1].GetProperty("Exclusions").GetProperty("Commander").GetInt32());
    }

}
