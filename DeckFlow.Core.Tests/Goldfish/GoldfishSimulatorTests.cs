using System.Text.Json;
using DeckFlow.Core.Goldfish;
using Xunit;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishSimulatorTests
{
    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void ArchetypeProfilesHaveValidOddsAndWeightedWinTurns(int bracket)
    {
        var rows = PodProfile.ArchetypesForBracket(bracket);
        var baseline = PodProfile.ForBracket(bracket);
        Assert.Equal(Enum.GetValues<PodArchetype>(), rows.Select(row => row.Profile.Archetype.GetValueOrDefault()));
        Assert.All(rows, row =>
        {
            Assert.Equal(bracket, row.Profile.Bracket);
            Assert.InRange(row.Odds, double.Epsilon, .5);
        });
        Assert.Equal(1, rows.Sum(row => row.Odds), 12);
        Assert.Equal(baseline.WinTurns.Minimum + 1, rows.Sum(row => row.Odds * row.Profile.WinTurns.Minimum), 12);
        Assert.Equal(baseline.WinTurns.Mode + 1, rows.Sum(row => row.Odds * row.Profile.WinTurns.Mode), 12);
        Assert.Equal(baseline.WinTurns.Maximum + 1, rows.Sum(row => row.Odds * row.Profile.WinTurns.Maximum), 12);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void RandomLineupsAreRepeatableAndFollowSeatOdds(int bracket)
    {
        const int games = 5_000;
        var profiles = PodProfile.ArchetypesForBracket(bracket);
        var seatCounts = new int[profiles.Count];
        for (int game = 0; game < games; game++)
        {
            var first = GoldfishSimulator.DrawLineup(profiles, null, 21, game);
            var repeat = GoldfishSimulator.DrawLineup(profiles, null, 21, game);
            Assert.Equal<PodProfile>(first, repeat);
            foreach (PodProfile profile in first)
            {
                seatCounts[(int)profile.Archetype.GetValueOrDefault()]++;
            }
        }

        foreach (var (profile, odds) in profiles)
        {
            double share = (double)seatCounts[(int)profile.Archetype.GetValueOrDefault()] / (games * PodRules.Rivals);
            Assert.InRange(share, odds - .02, odds + .02);
        }

        var report = GoldfishSimulator.Run(Midrange(), new() { Brackets = [bracket], Games = 100 });
        var main = Assert.Single(report.Pods);
        foreach (PodResult pace in report.PacePods)
        {
            Assert.Equal(main.Archetypes.Select(row => (row.Archetype, row.SeatShare, row.GamesPresent)),
                pace.Archetypes.Select(row => (row.Archetype, row.SeatShare, row.GamesPresent)));
        }
    }

    [Fact]
    public void NamedPodAllowsRepeatsAndIgnoresInputOrder()
    {
        var deck = Midrange();
        var options = new GoldfishOptions
        {
            Brackets = [3],
            Games = 100,
            RivalDelay = 0,
            Pod = [PodArchetype.Combo, PodArchetype.Aggro, PodArchetype.Combo],
        };
        var first = Assert.Single(GoldfishSimulator.Run(deck, options).Pods);
        var second = Assert.Single(GoldfishSimulator.Run(deck, options with { Pod = options.Pod!.Reverse().ToArray() }).Pods);
        Assert.Equal(first.WinRate, second.WinRate);
        Assert.Equal<PodArchetypeResult>(first.Archetypes, second.Archetypes);
        Assert.Equal(new[] { PodArchetype.Aggro, PodArchetype.Combo }, first.Archetypes.Select(row => row.Archetype));
        Assert.Equal(2d / 3, first.Archetypes[1].SeatShare);
        Assert.All(first.Archetypes, row =>
        {
            Assert.Equal(100, row.GamesPresent);
            Assert.Null(row.TwiceAsCommonWinRate);
            Assert.Null(row.HalfAsCommonWinRate);
        });
        Assert.Throws<ArgumentOutOfRangeException>(() => GoldfishSimulator.Run(deck, options with { Pod = [PodArchetype.Combo] }));
        Assert.Throws<ArgumentOutOfRangeException>(() => GoldfishSimulator.Run(deck, options with
        {
            Pod = [PodArchetype.Combo, PodArchetype.Combo, (PodArchetype)99],
        }));
    }

    [Fact]
    public void ReweightingMatchesHandWorkedExampleAndPreservesUniformRates()
    {
        var profiles = PodProfile.ArchetypesForBracket(4);
        var baseline = PodProfile.ForBracket(4);
        var uneven = new GoldfishStatistics();
        var uniform = new GoldfishStatistics();
        for (int seats = 0; seats <= PodRules.Rivals; seats++)
        {
            PodProfile[] lineup = Enumerable.Range(0, PodRules.Rivals)
                .Select(seat => profiles[seat < seats ? 0 : 1].Profile).ToArray();
            var game = new GoldfishGame(null, baseline, 1, 0, null, lineup: lineup);
            uneven.AddGame(seats is 0 or PodRules.Rivals ? GoldfishStatistics.Outcome.Combo : GoldfishStatistics.Outcome.None,
                1, game.Rivals, null);
            uniform.AddGame(GoldfishStatistics.Outcome.Combo, 1, game.Rivals, null);
            uniform.AddGame(GoldfishStatistics.Outcome.None, 1, game.Rivals, null);
        }

        var aggro = uneven.ArchetypeResults(4, true).Single(row => row.Archetype == PodArchetype.Aggro);
        Assert.Equal(.7, aggro.TwiceAsCommonWinRate.GetValueOrDefault(), 12);
        Assert.Equal(37d / 58, aggro.HalfAsCommonWinRate.GetValueOrDefault(), 12);
        Assert.Equal(.5, aggro.SeatShare);
        Assert.Equal(3, aggro.GamesPresent);
        Assert.Equal(GoldfishStatistics.Wilson(1, 3), aggro.WinRateInterval);

        aggro = uniform.ArchetypeResults(4, true).Single(row => row.Archetype == PodArchetype.Aggro);
        Assert.Equal(aggro.WinRate, aggro.TwiceAsCommonWinRate.GetValueOrDefault(), 12);
        Assert.Equal(aggro.WinRate, aggro.HalfAsCommonWinRate.GetValueOrDefault(), 12);
    }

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
