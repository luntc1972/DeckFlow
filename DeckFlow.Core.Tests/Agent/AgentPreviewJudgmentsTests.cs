using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using Xunit;

namespace DeckFlow.Core.Tests.Agent;

/// <summary>Tests how stored evaluations supply preview judgments.</summary>
public sealed class AgentPreviewJudgmentsTests
{
    /// <summary>Projects the source and content of a strategic assessment.</summary>
    [Fact]
    public void From_StrategicAssessmentGoal_ReturnsJudgment()
    {
        var goal = Goal(0, AgentGoalKind.StrategicAssessment) with
        {
            CandidateAssessment = AgentQualitativeAssessment.Favorable,
            EvidenceIds = [Guid.NewGuid()]
        };

        var judgment = Assert.Single(AgentPreviewJudgments.From(Evaluation(goal)));

        Assert.Equal("model judgment", judgment.Source);
        Assert.Equal(goal.Status, judgment.Status);
        Assert.Equal(goal.CandidateAssessment, judgment.CandidateAssessment);
        Assert.Equal(goal.Reason, judgment.Reason);
        Assert.Equal(goal.EvidenceIds, judgment.EvidenceIds);
    }

    /// <summary>Excludes measured goals from the judgment list.</summary>
    [Fact]
    public void From_MeasuredGoalsOnly_ReturnsEmpty()
    {
        Assert.Empty(AgentPreviewJudgments.From(Evaluation(Goal(0, AgentGoalKind.RoleCount))));
    }

    /// <summary>Preserves sealed goal indices and evaluation order.</summary>
    [Fact]
    public void From_MixedGoals_KeepsGoalIndex()
    {
        var evaluation = Evaluation(Goal(0, AgentGoalKind.RoleCount), Goal(1, AgentGoalKind.StrategicAssessment),
            Goal(2, AgentGoalKind.DeckCount), Goal(3, AgentGoalKind.StrategicAssessment));

        Assert.Equal(new[] { 1, 3 }, AgentPreviewJudgments.From(evaluation).Select(judgment => judgment.GoalIndex));
    }

    /// <summary>Handles missing goal records and evidence IDs from storage.</summary>
    [Fact]
    public void From_MissingStoredGoalsAndEvidence_ProjectsOnlyReadableJudgments()
    {
        Assert.Empty(AgentPreviewJudgments.From(Evaluation() with { Goals = null! }));

        var goal = Goal(2, AgentGoalKind.StrategicAssessment) with { EvidenceIds = null! };
        var evaluation = Evaluation(null!, Goal(1, AgentGoalKind.RoleCount) with { Goal = null! }, goal);

        var judgment = Assert.Single(AgentPreviewJudgments.From(evaluation));
        Assert.Equal(goal.GoalIndex, judgment.GoalIndex);
        Assert.Empty(judgment.EvidenceIds);
    }

    private static AgentEvaluationResult Evaluation(params AgentGoalEvaluation[] goals) => new()
    {
        Decision = AgentEvaluationDecision.ExplorationOnly,
        Reason = "Evaluation reason.",
        Goals = goals
    };

    private static AgentGoalEvaluation Goal(int index, AgentGoalKind kind) => new()
    {
        GoalIndex = index,
        Goal = new() { Kind = kind },
        Status = kind == AgentGoalKind.StrategicAssessment ? AgentGoalEvaluationStatus.Assessed : AgentGoalEvaluationStatus.Neutral,
        Reason = "Goal reason."
    };
}
