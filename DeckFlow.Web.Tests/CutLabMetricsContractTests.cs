using DeckFlow.Core.CutLab;
using DeckFlow.Web.Models.CutLab;
using DeckFlow.Web.Services.CutLab;
using Xunit;

namespace DeckFlow.Web.Tests;

/// <summary>Guards the shared Cut Lab metric contract against shape drift.</summary>
public sealed class CutLabMetricsContractTests
{
    /// <summary>Ensures the seven metric families stay aligned with the UI contract.</summary>
    [Fact]
    public void MetricFamilies_MatchTheSevenFamilyContract()
    {
        CutLabMetricFamily[] families = Enum.GetValues<CutLabMetricFamily>();

        Assert.Equal(7, families.Length);
        Assert.Equal(
            [
                CutLabMetricFamily.CommanderOnTime,
                CutLabMetricFamily.KeepableHand,
                CutLabMetricFamily.ManaColorReliability,
                CutLabMetricFamily.EarlyInteraction,
                CutLabMetricFamily.PlanPresence,
                CutLabMetricFamily.CategoryByTurn,
                CutLabMetricFamily.FloodScrewCurveRisk,
            ],
            families);
    }

    /// <summary>Ensures flood, screw, and curve remain separate rendered lines.</summary>
    [Fact]
    public void MetricKinds_KeepFloodScrewAndCurveDistinct()
    {
        CutLabMetricKind[] kinds = Enum.GetValues<CutLabMetricKind>();

        Assert.Contains(CutLabMetricKind.Flood, kinds);
        Assert.Contains(CutLabMetricKind.Screw, kinds);
        Assert.Contains(CutLabMetricKind.Curve, kinds);
    }

    /// <summary>Ensures the named noise-floor constants stay exposed and stable.</summary>
    [Fact]
    public void NoiseFloor_ExposesNamedConstants()
    {
        Assert.Equal(1.5, CutLabNoiseFloor.PercentPoints);
        Assert.Equal(1, CutLabNoiseFloor.Cards);
    }

    /// <summary>Keepable and its Screw mirror count as one changed family.</summary>
    [Fact]
    public void From_KeepableAndScrewMirrorMove_CountsOneFamily()
    {
        CutLabMetricValue[] before =
        [
            new() { Kind = CutLabMetricKind.KeepableHand, Family = CutLabMetricFamily.KeepableHand, Value = 90, Unit = CutLabMetricUnit.Percent },
            new() { Kind = CutLabMetricKind.Screw, Family = CutLabMetricFamily.FloodScrewCurveRisk, Value = 10, Unit = CutLabMetricUnit.Percent },
            new() { Kind = CutLabMetricKind.Flood, Family = CutLabMetricFamily.FloodScrewCurveRisk, Value = 3, Unit = CutLabMetricUnit.Cards },
            new() { Kind = CutLabMetricKind.Curve, Family = CutLabMetricFamily.FloodScrewCurveRisk, Value = 4, Unit = CutLabMetricUnit.Cards },
        ];
        CutLabMetricValue[] after = [before[0] with { Value = 82 }, before[1] with { Value = 18 }, before[2], before[3]];

        CutLabMetricDeltaSet actual = CutLabMetricDeltaSet.From(before, after);

        Assert.Equal(1, actual.ChangedFamilyCount);
        Assert.Contains(actual.Deltas, delta => delta.Kind == CutLabMetricKind.Screw && delta.IsMeaningful && delta.Direction == CutLabMetricDirection.Up);
    }

    /// <summary>Independent Flood changes still count despite a Screw change.</summary>
    [Fact]
    public void From_ScrewAndFloodMove_StillCountsFloodScrewCurveFamily()
    {
        CutLabMetricValue[] before =
        [
            new() { Kind = CutLabMetricKind.Screw, Family = CutLabMetricFamily.FloodScrewCurveRisk, Value = 10, Unit = CutLabMetricUnit.Percent },
            new() { Kind = CutLabMetricKind.Flood, Family = CutLabMetricFamily.FloodScrewCurveRisk, Value = 3, Unit = CutLabMetricUnit.Cards },
        ];
        CutLabMetricValue[] after = [before[0] with { Value = 18 }, before[1] with { Value = 5 }];

        CutLabMetricDeltaSet actual = CutLabMetricDeltaSet.From(before, after);

        Assert.Equal(1, actual.ChangedFamilyCount);
    }
}
