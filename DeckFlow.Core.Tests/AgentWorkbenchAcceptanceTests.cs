using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;

namespace DeckFlow.Core.Tests;

public sealed class AgentWorkbenchAcceptanceTests
{
    [Fact]
    public void UnknownGoalBlocksAcceptance()
    {
        var evaluation = Accepted() with
        {
            Goals =
            [
                new AgentGoalEvaluation
                {
                    GoalIndex = 0,
                    Goal = new AgentGoal(),
                    Status = AgentGoalEvaluationStatus.Unknown,
                    Reason = "No measurement was available."
                }
            ]
        };

        Assert.Equal((false, AgentProposalAcceptanceReason.UnknownGoal), AgentProposalAcceptance.CanAccept(evaluation, true));
    }

    [Theory]
    [InlineData(AgentEvaluationGateStatus.Unknown, false, AgentProposalAcceptanceReason.UnknownGate)]
    [InlineData(AgentEvaluationGateStatus.Failed, false, AgentProposalAcceptanceReason.FailedGate)]
    [InlineData(AgentEvaluationGateStatus.Diagnostic, true, AgentProposalAcceptanceReason.Accepted)]
    public void GateStatusDeterminesWhetherTheGateBlocks(AgentEvaluationGateStatus status, bool allowed,
        AgentProposalAcceptanceReason reason)
    {
        var evaluation = Accepted() with { Gates = [new AgentEvaluationGate { Status = status, Reason = "Test gate." }] };

        Assert.Equal((allowed, reason), AgentProposalAcceptance.CanAccept(evaluation, true));
    }

    [Fact]
    public void ExplorationOnlyAndStaleBaseBlockAcceptance()
    {
        var exploration = Accepted() with { Decision = AgentEvaluationDecision.ExplorationOnly };

        Assert.Equal((false, AgentProposalAcceptanceReason.DecisionNotAccepted), AgentProposalAcceptance.CanAccept(exploration, true));
        Assert.Equal((false, AgentProposalAcceptanceReason.StaleBase), AgentProposalAcceptance.CanAccept(Accepted(), false));
        Assert.Equal((true, AgentProposalAcceptanceReason.Accepted), AgentProposalAcceptance.CanAccept(Accepted(), true));
    }

    private static AgentEvaluationResult Accepted() => new() { Decision = AgentEvaluationDecision.Accepted, Reason = "Accepted." };
}
