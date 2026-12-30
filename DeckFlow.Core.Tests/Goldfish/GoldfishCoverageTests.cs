using DeckFlow.Core.Goldfish;
using Xunit;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Exercises coverage counts and warnings for partially modeled decks.</summary>
public sealed class GoldfishCoverageTests
{
    private static readonly GoldfishCard Commander = new() { Name = "Commander" };
    private static readonly GoldfishCard Land = new() { Name = "Land", IsLand = true };
    private static readonly GoldfishCard Partial = new()
    {
        Name = "Partial Spell",
        Lines = [new("Draw a card.", GoldfishLineStatus.Read), new("Draw a card, then discard a card.", GoldfishLineStatus.PartlyRead)],
    };
    private static readonly GoldfishCard None = new()
    {
        Name = "Unread Spell",
        Lines = [new("Annihilator 2.", GoldfishLineStatus.Unread)],
    };

    /// <summary>Counts card copies and lists only incomplete Oracle lines.</summary>
    [Fact]
    public void CoverageCountsCopiesAndListsOnlyIncompleteLines()
    {
        GoldfishDeck deck = Deck(Commander, Partial, Partial, None, Land with { Lines = None.Lines });
        GoldfishCoverage coverage = deck.Coverage;

        Assert.Equal(4, coverage.NonlandCopies);
        Assert.Equal(1, coverage.FullCopies);
        Assert.Equal(0.25, coverage.Share);
        var partial = Assert.Single(coverage.PartialCards);
        Assert.Equal(Partial.Name, partial.Name);
        Assert.Equal(GoldfishLineStatus.PartlyRead, Assert.Single(partial.Lines).Status);
        Assert.Equal(None.Name, Assert.Single(coverage.NoneCards).Name);

        string markdown = Format(deck);
        Assert.StartsWith("**Win rates are not reliable for this deck.** Only 25", markdown);
        Assert.Contains(Partial.Name, markdown);
        Assert.Contains(None.Name, markdown);
    }

    /// <summary>Warns about an incomplete commander even with high deck coverage.</summary>
    [Fact]
    public void IncompleteCommanderWarnsEvenAtHighCoverage()
    {
        var commander = Partial with { Name = Commander.Name };
        GoldfishDeck deck = Deck(commander, Enumerable.Repeat(new GoldfishCard { Name = "Full Spell" }, 10).ToArray());

        Assert.True(deck.Coverage.Share > 0.85);
        Assert.Equal(commander.Name, Assert.Single(deck.Coverage.IncompleteCommanders));
        Assert.StartsWith("**Win rates are not reliable for this deck.** Commander text is incompletely read for Commander.",
            Format(deck));
    }

    /// <summary>Treats the exact threshold and the all-land case as warning-free.</summary>
    [Fact]
    public void ExactThresholdAndAllLandDeckDoNotWarn()
    {
        GoldfishCard[] library = Enumerable.Repeat(new GoldfishCard { Name = "Full Spell" }, 16)
            .Concat(Enumerable.Repeat(Partial, 3)).ToArray();
        GoldfishDeck atThreshold = Deck(Commander, library);
        GoldfishDeck allLand = Deck(Land);

        Assert.Equal(0.85, atThreshold.Coverage.Share);
        Assert.StartsWith("# Commander goldfish report", Format(atThreshold));
        Assert.Equal(0, allLand.Coverage.NonlandCopies);
        Assert.Equal(1d, allLand.Coverage.Share);
        Assert.StartsWith("# Commander goldfish report", Format(allLand));
    }

    /// <summary>Preserves established simulation results when coverage metadata is added.</summary>
    [Fact]
    public void ReadingMetadataPreservesEstablishedFixtureResults()
    {
        var fixture = GoldfishCardProfilerTests.Profile(GoldfishCardProfilerTests.Card(
            "Test Spell", "Sorcery", "Draw a card. Scry 1.", "{0}", 0));
        var baselineSpell = fixture.Library[0] with
        {
            Effects = [new Effect(EffectKind.Draw, Trigger.Resolution, 1)],
            EffectLineIndexes = [],
            Lines = [],
        };
        var baseline = new GoldfishDeck(fixture.Commanders,
            new[] { baselineSpell }.Concat(fixture.Library.Skip(1)).ToArray(), fixture.Combos);
        var options = new GoldfishOptions { Games = 100, Seed = 17, Brackets = [3] };

        GoldfishReport expected = GoldfishSimulator.Run(baseline, options);
        GoldfishReport actual = GoldfishSimulator.Run(fixture, options);

        Assert.Equal(Snapshot(expected.Solo), Snapshot(actual.Solo));
        Assert.Equal(Snapshot(Assert.Single(expected.Pods)), Snapshot(Assert.Single(actual.Pods)));
    }

    /// <summary>Lists unread lines for an approximately modeled card only once.</summary>
    [Fact]
    public void ApproximateUnreadLinesListEachCardOnce()
    {
        var approximate = Partial with
        {
            Lines = [new("Draw cards.", GoldfishLineStatus.Approximate), None.Lines[0]]
        };
        var coverage = Deck(Commander, approximate, approximate, None).Coverage;

        var entry = Assert.Single(Assert.IsAssignableFrom<IReadOnlyList<GoldfishCoverage.ApproximateUnreadCard>>(
            coverage.ApproximateUnreadLines));
        Assert.Equal(approximate.Name, entry.Name);
        Assert.Equal(None.Lines[0], Assert.Single(entry.Lines));
        Assert.Empty(coverage.PartialCards);
        Assert.Equal(None.Name, Assert.Single(coverage.NoneCards).Name);
        Assert.True(System.Text.Json.JsonSerializer.SerializeToElement(coverage)
            .TryGetProperty("ApproximateUnreadLines", out _));
    }

    /// <summary>Omits the approximate unread section when no card is approximately modeled.</summary>
    [Fact]
    public void ApproximateUnreadLinesAreOmittedWithoutApproximateCards()
    {
        var coverage = Deck(Commander, Partial, None).Coverage;

        Assert.Null(coverage.ApproximateUnreadLines);
        Assert.False(System.Text.Json.JsonSerializer.SerializeToElement(coverage)
            .TryGetProperty("ApproximateUnreadLines", out _));
    }

    /// <summary>Builds a deck with the requested cards for coverage calculations.</summary>
    private static GoldfishDeck Deck(GoldfishCard commander, params GoldfishCard[] cards) =>
        new([commander], cards.Concat(Enumerable.Repeat(Land, 60 - cards.Length)).ToArray(), []);

    /// <summary>Formats the fixture report with its coverage section.</summary>
    private static string Format(GoldfishDeck deck)
    {
        var statistics = new GoldfishStatistics();
        statistics.Add(GoldfishStatistics.Outcome.CommanderDamage, 4);
        var report = new GoldfishReport(new PodResult(null, statistics, null), [],
            deck.UnmodelledCardNames, deck.Coverage);
        return GoldfishReportText.Format(report, []);
    }
}
