using DeckFlow.Core.Manabase;
using Xunit;

namespace DeckFlow.Core.Tests.Manabase;

public sealed class CedhLandTargetHybridTests
{
    [Fact]
    public void DisabledContext_MatchesHistoricFiveArgOverload()
    {
        double legacy = KarstenManabase.CedhLandTarget(100, 1, 1.5, 14);
        double explicitDisabled = KarstenManabase.CedhLandTarget(
            100, 1, 1.5, 14, 0, CedhLandContext.Disabled);

        Assert.Equal(Math.Max(28.0, KarstenManabase.SingletonLandTarget(100, 1, 1.5, 14) - 3.5), legacy, 6);
        Assert.Equal(legacy, explicitDisabled, 6);
    }

    [Fact]
    public void EnabledContext_NoBaseline_UsesCurveTargetWithSafetyFloor()
    {
        double target = KarstenManabase.CedhLandTarget(
            100, 1, 1.0, 11, 0, new CedhLandContext(null, 0, Enabled: true));

        Assert.Equal(25.974, target, 3);
        Assert.True(target > 22.0);
        Assert.True(target < 28.0);
    }

    [Fact]
    public void EnabledContext_BaselineNudgesTowardMean()
    {
        double target = KarstenManabase.CedhLandTarget(
            100, 1, 1.1, 12, 0, new CedhLandContext(25.0, 10, Enabled: true));

        // The midpoint between the 26.0075 curve target and the 25.0 baseline is 25.50375.
        Assert.Equal(25.50375, target, 3);
    }

    [Fact]
    public void EnabledContext_BaselineWithTooSmallSample_IsIgnored()
    {
        double target = KarstenManabase.CedhLandTarget(
            100, 1, 1.1, 12, 0, new CedhLandContext(25.0, 9, Enabled: true));

        Assert.Equal(26.0075, target, 4);
    }

    [Fact]
    public void EnabledContext_SafetyFloor_ClampsDegenerateLowCurve()
    {
        double target = KarstenManabase.CedhLandTarget(
            100, 1, 0.0, 24, 0, new CedhLandContext(null, 0, Enabled: true));

        Assert.Equal(22.0, target, 6);
    }

    [Fact]
    public void EnabledContext_HighBaseline_IsRaisedButClampedToCeiling()
    {
        double target = KarstenManabase.CedhLandTarget(
            100, 1, 4.9, 0, 0, new CedhLandContext(49.0, 18, Enabled: true));

        // The midpoint of 41.2805 and 49.0 is 45.14025 before the ceiling applies.
        Assert.Equal(45.0, target, 6);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(999.0)]
    public void EnabledContext_CorruptBaselineMean_FallsBackToCurveTarget(double mean)
    {
        double target = KarstenManabase.CedhLandTarget(
            100, 1, 1.5, 14, 0, new CedhLandContext(mean, 18, Enabled: true));

        Assert.Equal(26.7015, target, 4);
    }

    [Fact]
    public void EnabledContext_RitualCredit_ThreeRituals_ReducesTargetByWeight()
    {
        double withoutCredit = KarstenManabase.CedhLandTarget(
            100, 1, 1.1, 12, 0, new CedhLandContext(null, 0, Enabled: true));
        double withCredit = KarstenManabase.CedhLandTarget(
            100, 1, 1.1, 12, 0, new CedhLandContext(null, 0, Enabled: true), netPositiveRitualCount: 3, ritualLandCredit: true);

        Assert.Equal(1.5, withoutCredit - withCredit, 6);
    }

    [Fact]
    public void EnabledContext_RitualCredit_FlagOff_IsByteIdentical()
    {
        double baseline = KarstenManabase.CedhLandTarget(
            100, 1, 1.1, 12, 0, new CedhLandContext(null, 0, Enabled: true));
        double explicitOff = KarstenManabase.CedhLandTarget(
            100, 1, 1.1, 12, 0, new CedhLandContext(null, 0, Enabled: true), netPositiveRitualCount: 3, ritualLandCredit: false);

        Assert.Equal(baseline, explicitOff, 6);
    }

    [Fact]
    public void DisabledContext_RitualCredit_DoesNotApply()
    {
        double disabled = KarstenManabase.CedhLandTarget(
            100, 1, 1.1, 12, 0, CedhLandContext.Disabled, netPositiveRitualCount: 3, ritualLandCredit: true);
        double legacy = KarstenManabase.CedhLandTarget(100, 1, 1.1, 12, 0);

        Assert.Equal(legacy, disabled, 6);
    }

    [Fact]
    public void EnabledContext_RitualCredit_ZeroRituals_DoesNotChangeTarget()
    {
        double baseline = KarstenManabase.CedhLandTarget(
            100, 1, 1.1, 12, 0, new CedhLandContext(null, 0, Enabled: true));
        double withZero = KarstenManabase.CedhLandTarget(
            100, 1, 1.1, 12, 0, new CedhLandContext(null, 0, Enabled: true), netPositiveRitualCount: 0, ritualLandCredit: true);

        Assert.Equal(baseline, withZero, 6);
    }

    [Fact]
    public void EnabledContext_RitualCredit_NeverDropsBelowSafetyFloor()
    {
        double target = KarstenManabase.CedhLandTarget(
            100, 1, 0.0, 24, 0, new CedhLandContext(null, 0, Enabled: true), netPositiveRitualCount: 12, ritualLandCredit: true);

        Assert.Equal(22.0, target, 6);
    }
}
