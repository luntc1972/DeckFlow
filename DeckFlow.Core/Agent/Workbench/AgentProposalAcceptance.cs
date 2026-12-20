namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Computes the UI acceptance hint. ApplyAsync remains authoritative.</summary>
public static class AgentProposalAcceptance
{
    /// <summary>Checks the current preview base and the evaluation's gates, goals, and decision.</summary>
    /// <remarks>Mirrors AgentRevisionWorkflow.EvaluationRejection for apply. Diagnostic gates are allowed.</remarks>
    public static (bool Allowed, AgentProposalAcceptanceReason Reason) CanAccept(AgentEvaluationResult evaluation,
        bool previewBaseIsCurrent)
    {
        if (!previewBaseIsCurrent)
        {
            return (false, AgentProposalAcceptanceReason.StaleBase);
        }

        if (evaluation.Gates.Any(gate => gate.Status == AgentEvaluationGateStatus.Failed))
        {
            return (false, AgentProposalAcceptanceReason.FailedGate);
        }

        if (evaluation.Gates.Any(gate => gate.Status == AgentEvaluationGateStatus.Unknown))
        {
            return (false, AgentProposalAcceptanceReason.UnknownGate);
        }

        if (evaluation.Goals.Any(goal => goal.Status == AgentGoalEvaluationStatus.Unknown))
        {
            return (false, AgentProposalAcceptanceReason.UnknownGoal);
        }

        return evaluation.Decision == AgentEvaluationDecision.Accepted
            ? (true, AgentProposalAcceptanceReason.Accepted)
            : (false, AgentProposalAcceptanceReason.DecisionNotAccepted);
    }
}
