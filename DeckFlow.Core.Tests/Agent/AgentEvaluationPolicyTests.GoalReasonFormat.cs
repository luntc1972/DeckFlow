using System.Globalization;
using DeckFlow.Core.Agent;
using Xunit;

namespace DeckFlow.Core.Tests.Agent;

public sealed partial class AgentEvaluationPolicyTests
{
    private const decimal PreciseCastability = 0.8333333333333333333333333333m;

    /// <summary>Rounds the floor violation using invariant decimal notation.</summary>
    [Fact]
    public void Evaluate_PreciseFloorViolation_UsesInvariantRoundedNumbers()
    {
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            var goal = Castability() with { IsHard = true, Floor = 4 };

            Assert.Equal(
                "Observed 0.83 violates the sealed floor 4. The measurement is unchanged and provides no measured improvement.",
                EvaluateGoalReason(goal, PreciseCastability, PreciseCastability));
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }

    /// <summary>Rounds the observation and removes the ceiling's trailing zero.</summary>
    [Fact]
    public void Evaluate_PreciseCeilingViolation_RoundsAndTrimsNumbers()
    {
        var goal = Castability() with { IsHard = true, Ceiling = 0.50m };

        Assert.Equal(
            "Observed 0.83 violates the sealed ceiling 0.5. The measurement is unchanged and provides no measured improvement.",
            EvaluateGoalReason(goal, PreciseCastability, PreciseCastability));
    }

    /// <summary>Rounds measured regression in the tolerance comparison.</summary>
    [Fact]
    public void Evaluate_PreciseRegression_RoundsReasonNumbers()
    {
        var goal = Castability() with { RegressionTolerance = 0.01m };

        Assert.Equal("Regression 0.83 exceeds sealed tolerance 0.01.", EvaluateGoalReason(goal, PreciseCastability, 0));
    }

    /// <summary>Rounds measured progress and removes the minimum's trailing zero.</summary>
    [Fact]
    public void Evaluate_PreciseProgress_RoundsAndTrimsNumbers()
    {
        var goal = Castability() with { MinimumImprovement = 2.50m };

        Assert.Equal("Progress 0.83 falls below sealed minimum improvement 2.5.", EvaluateGoalReason(goal, 0, PreciseCastability));
    }

    /// <summary>Keeps progress below the minimum when two decimal places would make them equal.</summary>
    [Fact]
    public void Evaluate_NearlyEqualMinimumImprovement_StaysNeutral()
    {
        var goal = Castability() with { MinimumImprovement = 1m };
        var request = Observe(Tune(goal), 0, Measured(0), Measured(0.996m));

        var evaluation = Assert.Single(AgentEvaluationPolicy.Evaluate(request).Goals);

        Assert.Equal(AgentGoalEvaluationStatus.Neutral, evaluation.Status);
        Assert.Equal("Progress 0.996 falls below sealed minimum improvement 1.", evaluation.Reason);
    }

    /// <summary>Reports tiny nonzero regression to two significant digits.</summary>
    [Fact]
    public void Evaluate_TinyRegression_UsesTwoSignificantDigits()
    {
        Assert.Equal("Regression 0.00012 exceeds sealed tolerance 0.", EvaluateGoalReason(Castability(), 0.000123456m, 0));
    }

    /// <summary>Increases displayed precision when rounding would hide a floor violation.</summary>
    [Fact]
    public void Evaluate_NearlyEqualFloorViolation_DistinguishesComparedNumbers()
    {
        var goal = Castability() with { IsHard = true, Floor = 2.5m };
        const decimal measured = 2.4961234567890123456789012345m;

        Assert.Equal(
            "Observed 2.496 violates the sealed floor 2.5. The measurement is unchanged and provides no measured improvement.",
            EvaluateGoalReason(goal, measured, measured));
    }

    /// <summary>Uses all six decimal places when the measured value is just below the floor.</summary>
    [Fact]
    public void Evaluate_FloorViolationAtSixthDecimal_DistinguishesComparedNumbers()
    {
        var goal = Castability() with { IsHard = true, Floor = 2.5m };

        Assert.Equal(
            "Observed 2.499999 violates the sealed floor 2.5. The measurement is unchanged and provides no measured improvement.",
            EvaluateGoalReason(goal, 2.499999m, 2.499999m));
    }

    /// <summary>Preserves wording and short numbers in an existing regression reason.</summary>
    [Fact]
    public void Evaluate_ShortRegression_PreservesExistingReason()
    {
        Assert.Equal("Regression 0.01 exceeds sealed tolerance 0.", EvaluateGoalReason(Castability(), 80, 79.99m));
    }

    private static string EvaluateGoalReason(AgentGoal goal, decimal before, decimal after)
    {
        var request = Observe(Tune(goal), 0, Measured(before), Measured(after));
        return Assert.Single(AgentEvaluationPolicy.Evaluate(request).Goals).Reason;
    }
}
