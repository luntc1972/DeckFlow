using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.Models.Agent;

namespace DeckFlow.Studio.Services.Agent;

/// <summary>Checks a proposal decision against one captured run before any CLI call.</summary>
internal sealed class AgentProposalDecisionGuard(
    AgentRunStoreReader reader,
    AgentCliInFlightRegistry inFlight,
    TimeProvider timeProvider)
{
    internal const string OtherDecisionRunning = "Another decision for this run is still running.";
    private const string UnreadableRun = "Studio cannot read the run. Nothing was sent.";

    /// <summary>Returns a refusal, or null when the decision can proceed.</summary>
    internal AgentWorkbenchResult? Check(Guid runId, AgentProposalViewToken view, Guid operationId,
        bool accept, bool checkInFlight = true)
    {
        var read = reader.ReadRunWithProposals(runId, out var proposals);
        if (read.Status != AgentRunReadStatus.Ok || read.Value is not { } state)
        {
            return AgentWorkbenchResult.ExecutionFailure(operationId, UnreadableRun);
        }

        if (state.Finalization is not null)
        {
            return AgentWorkbenchResult.Rejected(operationId, "This run is already finished.", AgentErrorCode.RunFinalized);
        }

        if (checkInFlight && inFlight.Running(runId).Any(call => call.Command is "apply" or "reject"))
        {
            return AgentWorkbenchResult.Rejected(operationId, OtherDecisionRunning, null);
        }

        var proposal = proposals.FirstOrDefault(proposal => proposal.PreviewId == view.PreviewId.Value);
        if (proposal is null)
        {
            return AgentWorkbenchResult.Stale(operationId, "This proposal is no longer stored in the run.");
        }

        if (proposal.Decision is { } decision && proposal.Status is AgentStoredProposalStatus.Applied or AgentStoredProposalStatus.Rejected)
        {
            var verb = proposal.Status == AgentStoredProposalStatus.Applied ? "accepted" : "rejected";
            // Why: The owner reads this on the page beside other local decision times.
            var time = AgentRunClockText.FormatLocalTime(decision.RecordedAt, timeProvider.GetUtcNow(), timeProvider.LocalTimeZone);
            return AgentWorkbenchResult.Rejected(operationId, $"This proposal was already {verb} at {time}.",
                AgentErrorCode.ProposalAlreadyDecided);
        }

        if (state.CurrentRevisionId != view.CurrentRevisionId || proposal.Status == AgentStoredProposalStatus.Superseded)
        {
            return AgentWorkbenchResult.Stale(operationId,
                $"The run moved to {state.CurrentRevisionId}. This proposal was made against {proposal.BaseRevisionId}.");
        }

        if (string.IsNullOrEmpty(view.PreviewBlobHash) || !string.Equals(view.PreviewBlobHash, proposal.BlobHash, StringComparison.Ordinal))
        {
            return AgentWorkbenchResult.Stale(operationId,
                "The agent evaluated this proposal again. Check the new result before you decide.");
        }

        return accept ? CheckAcceptance(state, proposal.Preview.Evaluation, operationId) : null;
    }

    private AgentWorkbenchResult? CheckAcceptance(AgentRunState state, AgentEvaluationResult evaluation, Guid operationId)
    {
        if (evaluation.Gates is null || evaluation.Gates.Any(gate => gate is null)
            || evaluation.Goals is null || evaluation.Goals.Any(goal => goal?.EvidenceIds is null)
            || evaluation.TradeOffs is null || evaluation.TradeOffs.Any(goal => goal is null))
        {
            return AgentWorkbenchResult.Rejected(operationId, "The proposal evaluation is incomplete.", null);
        }

        var (allowed, reason) = AgentProposalAcceptance.CanAccept(evaluation, previewBaseIsCurrent: true);
        if (!allowed)
        {
            var message = reason switch
            {
                AgentProposalAcceptanceReason.FailedGate => "The proposal evaluation has a failed gate.",
                AgentProposalAcceptanceReason.UnknownGate => "The proposal evaluation has an unknown gate.",
                AgentProposalAcceptanceReason.UnknownGoal => "The proposal evaluation has an unknown goal.",
                _ => string.IsNullOrWhiteSpace(evaluation.Reason) ? "The proposal evaluation was not accepted." : evaluation.Reason
            };
            return AgentWorkbenchResult.Rejected(operationId, message, null);
        }

        if (state.Reservations is null || state.Reservations.Any(reservation => reservation?.Cost is null))
        {
            return AgentWorkbenchResult.ExecutionFailure(operationId, UnreadableRun);
        }

        return AgentRunBudgetRule.GetBudgetError(state, timeProvider.GetUtcNow(), AgentRunBudgetGate.Apply) is { } code
            ? AgentWorkbenchResult.Exhausted(operationId, AgentCliErrorText.Sentence(AgentWorkbenchOutcome.Exhausted, code), code)
            : null;
    }
}
