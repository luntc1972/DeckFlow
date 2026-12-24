using System.Text.Json;
using DeckFlow.Core.Goldfish;
using Xunit;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishSimulatorTests
{
    [Fact]
    public void SeedRepeatsEveryReportedValueAndBracketOrderDoesNotMatter()
    {
        GoldfishDeck deck = Midrange();
        var options = new GoldfishOptions { Games = 100, Seed = 1 };
        GoldfishReport first = GoldfishSimulator.Run(deck, options);
        GoldfishReport repeat = GoldfishSimulator.Run(deck, options);
        GoldfishReport otherSeed = GoldfishSimulator.Run(deck, options with { Seed = 2 });
        GoldfishReport reversed = GoldfishSimulator.Run(deck, options with { Brackets = [5, 4, 3] });

        Assert.Equal(Snapshot(first), Snapshot(repeat));
        Assert.NotEqual(Snapshot(first), Snapshot(otherSeed));
        Assert.Equal(Snapshot(first.Solo), Snapshot(reversed.Solo));
        Assert.Equal(first.Pods.Select(pod => Snapshot(pod)), reversed.Pods.Reverse().Select(pod => Snapshot(pod)));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(6)]
    public void RejectsUnknownBracket(int bracket)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PodProfile.ForBracket(bracket));
        Assert.Throws<ArgumentOutOfRangeException>(() => GoldfishSimulator.Run(Midrange(), new() { Brackets = [bracket] }));
    }

    [Theory]
    [InlineData(99)]
    [InlineData(20_001)]
    public void RejectsGameCountOutsideBounds(int games)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => GoldfishSimulator.Run(Midrange(), new() { Games = games }));
    }

    /// <summary>Checks matched pace scenarios against individually requested delays.</summary>
    [Fact]
    public void OmittedDelayAddsMatchedPaceRowsToTheZeroDelayResults()
    {
        GoldfishDeck deck = Midrange();
        var options = new GoldfishOptions { Games = 100, Brackets = [3, 5] };
        GoldfishReport report = GoldfishSimulator.Run(deck, options);
        GoldfishReport zero = GoldfishSimulator.Run(deck, options with { RivalDelay = 0 });

        Assert.Equal(Snapshot(zero.Solo), Snapshot(report.Solo));
        Assert.Equal(Snapshot(zero.Pods), Snapshot(report.Pods));
        Assert.Empty(zero.PacePods);
        Assert.Equal(new[] { 2, 2, 4, 4 }, report.PacePods.Select(pod => pod.RivalDelay));
        foreach (int delay in new[] { 2, 4 })
        {
            GoldfishReport explicitDelay = GoldfishSimulator.Run(deck, options with { RivalDelay = delay });
            Assert.Equal(delay, explicitDelay.RivalDelay);
            Assert.Empty(explicitDelay.PacePods);
            Assert.Equal(Snapshot(explicitDelay.Pods), Snapshot(report.PacePods.Where(pod => pod.RivalDelay == delay)));
        }
    }

    /// <summary>Checks that a half-turn clock excludes wins from the following turn.</summary>
    [Fact]
    public void SoloShareIncludesWinsThroughTheWholeTurnBeforeAHalfTurnClock()
    {
        var stats = new GoldfishStatistics();
        stats.Add(GoldfishStatistics.Outcome.Combo, 7);
        stats.Add(GoldfishStatistics.Outcome.Combat, 8);
        stats.Add(GoldfishStatistics.Outcome.None, 20);

        double[] cumulative = stats.CumulativeWins();
        Assert.Equal(1d / 3, GoldfishSimulator.SoloWinRateAtClock(cumulative, 7.5));
        Assert.Equal(2d / 3, GoldfishSimulator.SoloWinRateAtClock(cumulative, 8));
        Assert.Equal(2d / 3, GoldfishSimulator.SoloWinRateAtClock(cumulative, 21));
    }

    /// <summary>Checks the supported rival delay range.</summary>
    [Theory]
    [InlineData(-1)]
    [InlineData(9)]
    public void RejectsRivalDelayOutsideBounds(int delay)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => GoldfishSimulator.Run(Midrange(), new() { RivalDelay = delay }));
    }

    [Fact]
    public void HonorsCancellation()
    {
        Assert.Throws<OperationCanceledException>(() =>
            GoldfishSimulator.Run(Midrange(), new(), new CancellationToken(canceled: true)));
    }

    [Fact]
    public void PassivePodClocksFallInBracketRanges()
    {
        GoldfishDeck deck = Deck([Blank], [Blank]);
        GoldfishReport report = GoldfishSimulator.Run(deck, new() { Games = 5_000, Seed = 1 });
        double bracket3 = Assert.IsType<double>(report.Pods[0].PodClock);
        double bracket4 = Assert.IsType<double>(report.Pods[1].PodClock);
        double bracket5 = Assert.IsType<double>(report.Pods[2].PodClock);
        Assert.InRange(bracket3, 7, 9);
        Assert.InRange(bracket4, 5, 7);
        Assert.InRange(bracket5, 4, 6);
        Assert.True(bracket3 > bracket4 && bracket4 > bracket5);
    }

    [Fact]
    public void MidrangeWinsLessOftenAtBracketFive()
    {
        GoldfishReport report = GoldfishSimulator.Run(Midrange(), new() { Brackets = [3, 5], Games = 2_000, Seed = 1 });
        Assert.True(report.Pods[0].WinRate > report.Pods[1].WinRate);
    }

    [Fact]
    public void WilsonAndQuartilesMatchHandComputedValues()
    {
        var statistics = new GoldfishStatistics();
        foreach (int turn in new[] { 2, 4, 6, 12 })
        {
            statistics.Add(GoldfishStatistics.Outcome.Combo, turn);
        }

        statistics.Add(GoldfishStatistics.Outcome.RivalWin, 7);
        var result = new PodResult(3, statistics, 7);
        Assert.Equal(.8, result.WinRate);
        Assert.Equal(.3755, result.WinRateInterval.Lower, 4);
        Assert.Equal(.9638, result.WinRateInterval.Upper, 4);
        Assert.Equal((3.5, 5d, 7.5), result.WinTurns.GetValueOrDefault());
        Assert.Equal(new[] { 0, .2, .2, .4, .4, .6 }, result.CumulativeWins.Take(6));
        Assert.Equal((4, 0, 0, 0), result.Wins);
        Assert.Equal((1, 0), result.Losses);
    }

    // Include tuple fields when comparing every published value, including the interval and outcome counts.
    internal static string Snapshot<T>(T value) => JsonSerializer.Serialize(value, new JsonSerializerOptions { IncludeFields = true });

    private static GoldfishDeck Midrange()
    {
        GoldfishCard commander = Spell("Commander", 3) with
        {
            IsPermanent = true,
            IsCreature = true,
            Types = CardType.Creature,
            Power = 8,
            HasHaste = true,
        };
        GoldfishCard pressure = commander with { Name = "Pressure", Power = 7 };
        GoldfishCard finisher = Spell("Drain", 4) with
        {
            Effects = [new Effect(EffectKind.OpponentLifeLoss, Trigger.Resolution, 12)],
        };
        GoldfishCard[] library = Enumerable.Repeat(Land, 38)
            .Concat(Enumerable.Repeat(pressure, 29)).Concat(Enumerable.Repeat(finisher, 32)).ToArray();
        return new GoldfishDeck([commander], library, []);
    }

    internal static GoldfishCard Blank => new() { Name = "Blank", CastingCost = new Cost { IsPayable = false } };

    internal static GoldfishCard Land => new()
    {
        Name = "Plains",
        IsLand = true,
        HasLandFace = true,
        IsBasicLand = true,
        EntersUntapped = true,
        LandMana = new Mana(ManaColor.White, 1),
        LandTypes = ManaColor.White,
        IsModelled = true,
        Types = CardType.Land,
    };

    internal static GoldfishCard Spell(string name, int generic) => new()
    {
        Name = name,
        ManaValue = generic,
        CastingCost = new Cost { Generic = generic },
        IsModelled = true,
    };

    internal static GoldfishDeck Deck(GoldfishCard[] commanders, GoldfishCard[] opening, params GoldfishCombo[] combos) =>
        new(commanders, opening.Concat(Enumerable.Repeat(Blank, 60 - opening.Length)).ToArray(), combos);
}
