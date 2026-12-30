using System.Text;
using DeckFlow.Core.Goldfish;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Verifies the rules applied when classifying and confirming table threats.</summary>
public sealed partial class TableThreatTests
{
    /// <summary>A cost below two points is rejected even when it exceeds four standard errors.</summary>
    [Fact]
    public void DiscoveryRejectsCostBelowTwoPoints()
    {
        var (finder, games) = ScriptDiscovery(25_000, 12_251, 12_249);

        var threat = Assert.Single(finder.Find(games, default));
        Assert.Equal("Scripted threat 2", threat.CardName);
        Assert.Equal(0.02008, threat.Cost);
    }

    /// <summary>Each deck keeps only its three largest costs, even when the best card was recorded later.</summary>
    [Fact]
    public void DiscoveryKeepsThreeLargestCostsPerDeck()
    {
        var (finder, games) = ScriptDiscovery(100, 35, 20, 30, 25, 75);

        Assert.Collection(finder.Find(games, default),
            threat => Assert.Equal((1, "Scripted threat 2", 0.60), (threat.Seat, threat.CardName, threat.Cost)),
            threat => Assert.Equal((1, "Scripted threat 4", 0.50), (threat.Seat, threat.CardName, threat.Cost)),
            threat => Assert.Equal((1, "Scripted threat 3", 0.40), (threat.Seat, threat.CardName, threat.Cost)),
            threat => Assert.Equal((2, "Scripted threat 5", 0.50), (threat.Seat, threat.CardName, threat.Cost)));
    }

    /// <summary>A precise loss below two points fails confirmation.</summary>
    [Fact]
    public void ConfirmationRejectsLossBelowTwoPoints()
    {
        var finder = new TableThreatFinder(ThreatPod());
        var threat = new TableThreatFinder.Threat(1, 2, ThreatName, 0, 0, 0, 0, 0, 0);

        Assert.Null(finder.Confirm(threat, ScriptPairedLosses(2_000, 39), default));
    }

    /// <summary>A loss of two points fails confirmation when it is below three standard errors.</summary>
    [Fact]
    public void ConfirmationRejectsLossBelowThreeStandardErrors()
    {
        var finder = new TableThreatFinder(ThreatPod());
        var threat = new TableThreatFinder.Threat(1, 2, ThreatName, 0, 0, 0, 0, 0, 0);

        Assert.Null(finder.Confirm(threat, ScriptPairedLosses(100, 2), default));
    }

    /// <summary>Discovery and each confirmation use distinct game-number ranges.</summary>
    [Fact]
    public void ConfirmationUsesFreshGameNumbers()
    {
        var (finder, games) = ScriptDiscovery(100, 20, 25);
        var confirmationStarts = new List<int>();

        finder.Analyze(Seed, new TableThreatSettings(), default,
            (_, _, count, _, first) =>
            {
                Assert.Equal(40_000_000, first);
                Assert.Equal(50_000, count);
                return games;
            },
            (_, _, first, _, _) =>
            {
                confirmationStarts.Add(first);
                return new TableThreatPairs();
            });

        Assert.Equal(new[] { 50_000_000, 51_000_000 }, confirmationStarts);
    }

    /// <summary>A flagged card that fails confirmation is counted as dropped and omitted from the report.</summary>
    [Fact]
    public void FailedConfirmationIsCountedButCardIsNotListed()
    {
        var (finder, games) = ScriptDiscovery(100, 20);
        var settings = new TableThreatSettings(ConfirmationPairs: 100);
        var results = finder.Analyze(Seed, settings, default,
            (_, _, _, _, _) => games,
            (_, _, _, _, _) => ScriptPairedLosses(100, 2));

        Assert.Equal(1, results[1].Dropped);
        Assert.Empty(results[1].Confirmed);
        SeatResult[] seats = Enumerable.Range(1, 4).Select(position =>
            new SeatResult(0, 0, 0, 0, null, null, null, 0, [], [])
            { Position = position, Name = $"Commander {position}" }).ToArray();
        var text = new StringBuilder();
        TableThreatReportText.Append(text, seats, results);

        Assert.Contains("Of the flagged cards, 1 did not hold up in the fresh games.", text.ToString());
        Assert.DoesNotContain("Scripted threat 1", text.ToString());
    }

    /// <summary>Creates controlled discovery observations for a threat-rule fixture.</summary>
    private static (TableThreatFinder Finder, TableRecordedGames Games) ScriptDiscovery(
        int gamesPerGroup, params int[] earlyWins)
    {
        GoldfishDeck[] decks = ThreatPod();
        GoldfishCard[] threats = earlyWins.Select((_, index) => Drain($"Scripted threat {index + 1}", 1)).ToArray();
        decks[0] = new GoldfishDeck(decks[0].Commanders, [.. threats, .. decks[0].Library.Skip(threats.Length)], []);
        var rows = new byte[2 * gamesPerGroup * TableRecordedGames.RowSize];
        for (int game = 0; game < 2 * gamesPerGroup; game++)
        {
            int offset = game * TableRecordedGames.RowSize;
            bool deckTwoWins = game < gamesPerGroup;
            rows[offset] = deckTwoWins ? (byte)2 : (byte)3;
            int slot = offset + 1;
            for (int card = 0; card < threats.Length; card++)
            {
                if (deckTwoWins ? game < earlyWins[card] : game - gamesPerGroup < gamesPerGroup - earlyWins[card])
                {
                    rows[slot++] = (byte)(decks[0].Commanders.Count + card);
                }
            }
        }

        return (new TableThreatFinder(decks), new TableRecordedGames([rows]));
    }

    /// <summary>Creates control and intervention outcomes for paired threat comparisons.</summary>
    private static TableThreatPairs ScriptPairedLosses(int count, int losses)
    {
        var rows = new byte[count * TableThreatPairs.RowSize];
        for (int row = 0; row < count; row++)
        {
            rows[row * TableThreatPairs.RowSize] = TableThreatPairs.Encode(null, row < losses ? 1 : null);
        }

        var pairs = new TableThreatPairs();
        pairs.Add(rows);
        return pairs;
    }
}
