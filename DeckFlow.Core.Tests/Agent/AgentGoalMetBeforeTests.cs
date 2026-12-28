using DeckFlow.Core.Agent;
using Xunit;

namespace DeckFlow.Core.Tests.Agent;

/// <summary>Tests reporting of goal satisfaction before a proposal.</summary>
public sealed class AgentGoalMetBeforeTests
{
    /// <summary>Uses the recorded before value for both sealed bounds.</summary>
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(6, false)]
    public void WasReportedMetBefore_BoundedGoal_UsesBeforeValue(int before, bool expected)
    {
        var goal = Evaluate(new() { Floor = 3, Ceiling = 5 }, before);

        Assert.Equal<bool?>(expected, AgentEvaluationPolicy.WasReportedMetBefore(goal));
    }

    /// <summary>Includes a before value equal to a sealed bound.</summary>
    [Theory]
    [InlineData(3, null, 3)]
    [InlineData(null, 5, 5)]
    public void WasReportedMetBefore_ValueOnTheBound_IsMet(int? floor, int? ceiling, int before)
    {
        var goal = Evaluate(new() { Floor = floor, Ceiling = ceiling }, before);

        Assert.True(AgentEvaluationPolicy.WasReportedMetBefore(goal));
    }

    /// <summary>Reports unknown when the before value is unavailable.</summary>
    [Fact]
    public void WasReportedMetBefore_NoBeforeValue_ReturnsNull()
    {
        var requiredPackage = Evaluate(new() { Kind = AgentGoalKind.RequiredPackage }, null) with { Measurement = null };
        var roleCount = Evaluate(new() { Kind = AgentGoalKind.RoleCount, Floor = 3 }, null);
        var unknownMeasurement = roleCount with { Status = AgentGoalEvaluationStatus.Unknown };

        Assert.Null(AgentEvaluationPolicy.WasReportedMetBefore(requiredPackage));
        Assert.Null(AgentEvaluationPolicy.WasReportedMetBefore(unknownMeasurement));
    }

    /// <summary>Reports that an unbounded maintain goal was met before.</summary>
    [Fact]
    public void WasReportedMetBefore_MaintainGoalWithoutBounds_IsMet()
    {
        var goal = Evaluate(new() { Direction = AgentGoalDirection.Maintain }, 1);

        Assert.True(AgentEvaluationPolicy.WasReportedMetBefore(goal));
    }

    /// <summary>Requires improvement for an unbounded directional goal.</summary>
    [Fact]
    public void WasReportedMetBefore_ImprovementGoalWithoutBounds_IsNotMet()
    {
        var goal = Evaluate(new() { Direction = AgentGoalDirection.Increase }, 1);

        Assert.False(AgentEvaluationPolicy.WasReportedMetBefore(goal));
    }

    private static AgentGoalEvaluation Evaluate(AgentGoal goal, decimal? before) => new()
    {
        GoalIndex = 0,
        Goal = goal,
        Status = AgentGoalEvaluationStatus.RegressionBeyondTolerance,
        Reason = "The candidate regressed.",
        Measurement = new() { Goal = goal, Before = before, After = 0 },
        MeetsBounds = false
    };
}
