namespace DeckFlow.Core.Agent;

/// <summary>Determines the status of a stored proposal from the run's decisions and current revision.</summary>
internal static class AgentProposalStatusRule
{
    /// <summary>
    /// Returns the last Apply or, if none exists, the last Reject for the candidate.
    /// A missing decision list is empty, and null entries are ignored.
    /// With no matching decision, returns Pending or Superseded with a null decision.
    /// </summary>
    internal static (AgentStoredProposalStatus Status, AgentRunDecision? Decision) Status(
        AgentRunState state, Guid baseRevisionId, Guid candidateRevisionId)
    {
        // A refused rollback can record a Reject against an already applied candidate.
        var apply = state.Decisions?.LastOrDefault(decision =>
            decision is { Operation: AgentOperation.Apply } && decision.RevisionId == candidateRevisionId);
        if (apply is not null)
        {
            return (AgentStoredProposalStatus.Applied, apply);
        }

        var reject = state.Decisions?.LastOrDefault(decision =>
            decision is { Operation: AgentOperation.Reject } && decision.RevisionId == candidateRevisionId);
        if (reject is not null)
        {
            return (AgentStoredProposalStatus.Rejected, reject);
        }

        return (state.Finalization is null && baseRevisionId == state.CurrentRevisionId
            ? AgentStoredProposalStatus.Pending
            : AgentStoredProposalStatus.Superseded, null);
    }
}
