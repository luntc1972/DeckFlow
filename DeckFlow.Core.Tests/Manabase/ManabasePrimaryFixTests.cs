using System.Collections.Generic;

using DeckFlow.Core.Manabase;

namespace DeckFlow.Core.Tests;

/// <summary>
/// Covers <see cref="ManabaseReport.PrimaryFix"/> — the "biggest fix" callout selector. The
/// regression that motivated it: a color picked by the composite signal (under-supported demanding
/// cards) while holding a raw source <i>surplus</i> rendered "add ~-14 more Green source(s)".
/// </summary>
public sealed class ManabasePrimaryFixTests
{
    private static ColorSourceFinding Finding(
        ManaColor color,
        double actual,
        int required,
        int underSupported = 0,
        string driving = "Driver",
        string worst = "Worst") =>
        new()
        {
            Color = color,
            ActualSources = actual,
            RequiredSources = required,
            DrivingSpell = driving,
            UnderSupportedCount = underSupported,
            DemandingCardCount = underSupported,
            WorstSpell = worst,
        };

    private static ManabaseReport Report(
        int actualLands,
        double targetLands,
        params ColorSourceFinding[] findings) =>
        new()
        {
            ActualLands = actualLands,
            TargetLands = targetLands,
            ColorFindings = findings,
            Summary = "test",
            ColorSpellCounts = new Dictionary<ManaColor, int> { [ManaColor.Green] = 44, [ManaColor.Red] = 10 },
        };

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    public void CompositeProblem_UsesSurvivingDemandingCount(int demandingCount, bool expected)
    {
        ColorSourceFinding finding = Finding(ManaColor.Blue, 30, 20, underSupported: 2) with
        {
            DemandingCardCount = demandingCount,
        };

        Assert.Equal(expected, finding.IsCompositeProblem);
    }

    [Fact]
    public void RawColorDeficit_RecommendsAddingSources()
    {
        // Green short 4.5 sources (10.5 vs 15) — the real raw deficit.
        ManabaseReport report = Report(
            actualLands: 38,
            targetLands: 37.0,
            Finding(ManaColor.Green, actual: 10.5, required: 15, underSupported: 3, driving: "Craterhoof"));

        ManabasePrimaryFix fix = report.PrimaryFix;

        Assert.Equal(ManabaseFixKind.ColorSources, fix.Kind);
        Assert.Equal(ManaColor.Green, fix.Color);
        Assert.Equal(5, fix.Amount); // ceil(15 - 10.5) = ceil(4.5) = 5
        Assert.Equal("Craterhoof", fix.Spell);
    }

    [Fact]
    public void NoColorShortButLandsShort_RecommendsAddingLands()
    {
        // The reported bug's shape: both colors raw-adequate (surplus) but under-supported, and the
        // land count is short. Must point at lands, never "add ~-14 sources". Green's 12/44
        // under-supported (> tolerance ceil(44·0.15)=7) is broad enough that the sim CORROBORATES the
        // land shortfall — so the land advice is genuine and survives the ramp-cover gate.
        ManabaseReport report = Report(
            actualLands: 36,
            targetLands: 37.4,
            Finding(ManaColor.Green, actual: 28.5, required: 14, underSupported: 12),
            Finding(ManaColor.Red, actual: 23.5, required: 14, underSupported: 2));

        ManabasePrimaryFix fix = report.PrimaryFix;

        Assert.False(report.LandShortfallCoveredByRamp);
        Assert.Equal(ManabaseFixKind.Lands, fix.Kind);
        Assert.Equal(1, fix.Amount); // rounded display count: 37.4 - 36 = 1.4 -> ~1
        Assert.Null(fix.Color);
    }

    [Fact]
    public void LandShortfallOfOnePointZeroFive_RoundsToOneForPrimaryFix()
    {
        ManabaseReport report = Report(
            actualLands: 36,
            targetLands: 37.05,
            Finding(ManaColor.Green, actual: 28.5, required: 14, underSupported: 12),
            Finding(ManaColor.Red, actual: 23.5, required: 14, underSupported: 2));

        ManabasePrimaryFix fix = report.PrimaryFix;

        Assert.Equal(ManabaseFixKind.Lands, fix.Kind);
        Assert.Equal(1, fix.Amount);
    }

    [Fact]
    public void LandShortButSimClean_DoesNotRecommendLands()
    {
        // Disa-the-Restless shape: land-light on the Karsten count (36 vs 37.4) but every color is
        // over-supported and only a hair under-supported (1/44 green, 0/10 red, both within
        // tolerance). Cheap ramp covers the paper gap, so "add lands" would contradict the Solid
        // verdict — the callout must fall through to demanding-card / no-op guidance, never Lands.
        ManabaseReport report = Report(
            actualLands: 36,
            targetLands: 37.4,
            Finding(ManaColor.Green, actual: 28.5, required: 14, underSupported: 1, worst: "Eldritch Evolution"),
            Finding(ManaColor.Red, actual: 23.5, required: 14, underSupported: 0));

        Assert.True(report.LandShortfallCoveredByRamp);
        Assert.NotEqual(ManabaseFixKind.Lands, report.PrimaryFix.Kind);
    }

    [Fact]
    public void LandShortfallCoveredByRamp_FalseWhenLandsAdequate()
    {
        // Land count fine (within one of target) — the property only ever fires on a real paper
        // shortfall, so an adequate base is never "covered by ramp".
        ManabaseReport report = Report(
            actualLands: 38,
            targetLands: 37.4,
            Finding(ManaColor.Green, actual: 28.5, required: 14, underSupported: 0),
            Finding(ManaColor.Red, actual: 23.5, required: 14, underSupported: 0));

        Assert.False(report.LandShortfallCoveredByRamp);
    }

    [Fact]
    public void LandShortfallCoveredByRamp_FalseWhenColorRawShort()
    {
        // Land-light AND a color is genuinely raw-short (Green 10 vs 15) — a real problem the base
        // can fix, so the shortfall is NOT covered and land/color advice still applies.
        ManabaseReport report = Report(
            actualLands: 36,
            targetLands: 37.4,
            Finding(ManaColor.Green, actual: 10.0, required: 15, underSupported: 5, driving: "Craterhoof"),
            Finding(ManaColor.Red, actual: 23.5, required: 14, underSupported: 0));

        Assert.False(report.LandShortfallCoveredByRamp);
    }

    [Fact]
    public void AllUnderSupportedPrunedAsStructural_ReturnsNone()
    {
        ManabaseReport report = Report(38, 37.4,
            Finding(ManaColor.Green, 28.5, 14, underSupported: 2, worst: "X") with
            {
                DemandingCardCount = 0,
            });

        Assert.Equal(ManabaseFixKind.None, report.PrimaryFix.Kind);
        Assert.Empty(report.PrimaryFix.Spell);
    }

    [Fact]
    public void DemandingCardsSurvive_NamesWorstDemandingSpellAndCount()
    {
        ManabaseReport report = Report(38, 37.4,
            Finding(ManaColor.Green, 28.5, 14, underSupported: 2, worst: "X") with
            {
                DemandingCardCount = 1,
                WorstDemandingSpell = "Y",
            });

        Assert.Equal(ManabaseFixKind.DemandingCards, report.PrimaryFix.Kind);
        Assert.Equal("Y", report.PrimaryFix.Spell);
        Assert.Equal(1, report.PrimaryFix.DemandingCount);
    }

    [Fact]
    public void LandsAdequateButDemandingCards_RecommendsTrimmingTopEnd()
    {
        // Lands fine, colors raw-adequate, but the weakest color still has demanding spells.
        ManabaseReport report = Report(
            actualLands: 38,
            targetLands: 37.4,
            Finding(ManaColor.Green, actual: 28.5, required: 14, underSupported: 7, worst: "Avatar Kyoshi") with
            {
                DemandingCardCount = 7,
                WorstDemandingSpell = "Avatar Kyoshi",
            },
            Finding(ManaColor.Red, actual: 23.5, required: 14, underSupported: 0));

        ManabasePrimaryFix fix = report.PrimaryFix;

        Assert.Equal(ManabaseFixKind.DemandingCards, fix.Kind);
        Assert.Equal(ManaColor.Green, fix.Color);
        Assert.Equal(7, fix.DemandingCount);
        Assert.Equal("Avatar Kyoshi", fix.Spell);
    }

    [Fact]
    public void EverythingAdequate_RecommendsNothing()
    {
        ManabaseReport report = Report(
            actualLands: 38,
            targetLands: 37.4,
            Finding(ManaColor.Green, actual: 28.5, required: 14, underSupported: 0),
            Finding(ManaColor.Red, actual: 23.5, required: 14, underSupported: 0));

        Assert.Equal(ManabaseFixKind.None, report.PrimaryFix.Kind);
    }

    [Fact]
    public void RawColorDeficit_WinsOverShortLands()
    {
        // A genuine raw color deficit is more actionable than a generic land shortfall.
        ManabaseReport report = Report(
            actualLands: 35,
            targetLands: 37.4,
            Finding(ManaColor.Green, actual: 10.0, required: 15, underSupported: 5, driving: "Craterhoof"),
            Finding(ManaColor.Red, actual: 23.5, required: 14, underSupported: 1));

        ManabasePrimaryFix fix = report.PrimaryFix;

        Assert.Equal(ManabaseFixKind.ColorSources, fix.Kind);
        Assert.Equal(ManaColor.Green, fix.Color);
    }

    [Fact]
    public void PrimaryFix_NeverEmitsNegativeAmount()
    {
        // The original defect: ceil(Deficit) on an oversupplied weakest color yields a negative.
        ManabaseReport report = Report(
            actualLands: 36,
            targetLands: 37.4,
            Finding(ManaColor.Green, actual: 28.5, required: 14, underSupported: 7),
            Finding(ManaColor.Red, actual: 23.5, required: 14, underSupported: 2));

        Assert.True(report.PrimaryFix.Amount >= 0);
    }

    [Fact]
    public void NoColorFindings_IsNone()
    {
        ManabaseReport report = new()
        {
            ActualLands = 38,
            TargetLands = 37.0,
            ColorFindings = System.Array.Empty<ColorSourceFinding>(),
            Summary = "test",
        };

        Assert.Equal(ManabaseFixKind.None, report.PrimaryFix.Kind);
    }

    [Fact]
    public void DeficitExactlyOneSource_DoesNotRecommendAddingSources()
    {
        // Deficit of exactly 1 is within tolerance (rule is Deficit > 1) — the callout must not say
        // "add ~1 source"; with adequate lands and no other issue it falls through to None.
        ManabaseReport report = Report(
            actualLands: 38,
            targetLands: 37.0,
            Finding(ManaColor.Red, actual: 24, required: 25));

        Assert.NotEqual(ManabaseFixKind.ColorSources, report.PrimaryFix.Kind);
    }
}
