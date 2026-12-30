using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.Models.Agent;

namespace DeckFlow.Studio.Services.Agent;

/// <summary>Keeps the owner's decision state for the run shown on the page.</summary>
internal sealed class AgentDecisionViewState
{
    private readonly Dictionary<string, string> _reasons = new(StringComparer.Ordinal);
    private readonly List<AgentWorkbenchProposal> _runningDecisions = [];
    private readonly Dictionary<Guid, AgentCliInFlightCall> _endedCalls = [];
    private AwaitedDecision? _awaitedDecision;
    private string? _runId;
    private AgentWorkbenchProposal? _clickedProposal;
    private AgentWorkbenchProposal? _pendingProposal;

    internal bool IsReasonOpen { get; set; }

    internal bool IsClosed { get; private set; }

    internal void KeepRefusedProposal(AgentWorkbenchProposal proposal)
    {
        _clickedProposal = proposal;
        ClearPendingProposal(proposal);
    }

    internal AgentWorkbenchProposal? GetRefusedProposal(AgentDecisionRefusal refusal, AgentWorkbenchProposal? storedProposal) =>
        // Why: A snapshot refresh can display the refusal before the decision handler returns.
        _pendingProposal is { } pending && pending.PreviewId == refusal.PreviewId.Value ? pending :
        _clickedProposal is { } clicked && clicked.PreviewId == refusal.PreviewId.Value ? clicked : storedProposal;

    internal void LeaveRefusal() => _clickedProposal = null;

    internal void Close() => IsClosed = true;

    internal string? StoredPreviewId { get; private set; }

    internal void SelectProposal()
    {
        IsClosed = false;
        StoredPreviewId = null;
    }

    private void CloseAfterDecision(string? previewId)
    {
        Close();
        StoredPreviewId = previewId;
        if (previewId is not null)
        {
            _reasons.Remove(previewId);
        }
    }

    internal string GetReason(string? previewId) =>
        previewId is null ? string.Empty : _reasons.GetValueOrDefault(previewId, string.Empty);

    internal void SetReason(string previewId, string reason) => _reasons[previewId] = reason;

    internal bool HasAwaitedDecision => _awaitedDecision is not null;

    internal bool IsDecisionRunning => HasAwaitedDecision || _runningDecisions.Count > 0;

    internal AgentCliInFlightCall? EndedAwaitedCall { get; private set; }

    internal static bool IsDecisionCommand(AgentCliInFlightCall call) => call.Command is "apply" or "reject";

    internal AgentWorkbenchProposal? GetAwaitedProposal(string? previewId) =>
        _awaitedDecision?.Proposal is { } awaited && awaited.PreviewId == previewId ? awaited : null;

    internal void BeginDecision(AgentWorkbenchProposal proposal)
    {
        _runningDecisions.Add(proposal);
        _pendingProposal = proposal;
    }

    internal bool IsPendingProposal(AgentWorkbenchProposal proposal) => ReferenceEquals(_pendingProposal, proposal);

    internal void ClearPendingProposal(AgentWorkbenchProposal proposal)
    {
        // Why: A result from an earlier click must not discard a newer click.
        if (IsPendingProposal(proposal))
        {
            _pendingProposal = null;
        }
    }

    internal void EndDecision(AgentWorkbenchProposal proposal, AgentWorkbenchResult? result)
    {
        var index = _runningDecisions.FindIndex(running => ReferenceEquals(running, proposal));
        if (index < 0)
        {
            return;
        }

        _runningDecisions.RemoveAt(index);
        if (result is { Outcome: AgentWorkbenchOutcome.TimedOut, ErrorCode: null } && !HasAwaitedDecision)
        {
            _awaitedDecision = new(proposal, result.OperationId);
            EndedAwaitedCall = _endedCalls.GetValueOrDefault(result.OperationId);
        }

        if (_runningDecisions.Count == 0)
        {
            _endedCalls.Clear();
        }

        if (result?.Outcome == AgentWorkbenchOutcome.Succeeded)
        {
            CloseAfterDecision(proposal.PreviewId);
        }
    }

    internal void NoteEndedCall(AgentCliInFlightCall call)
    {
        if (!IsDecisionCommand(call) || !Guid.TryParse(_runId, out var runId) || call.RunId != runId)
        {
            return;
        }

        if (_runningDecisions.Count > 0)
        {
            _endedCalls[call.OperationId] = call;
        }

        if (_awaitedDecision?.OperationId == call.OperationId)
        {
            EndedAwaitedCall = call;
        }
    }

    internal DecisionEnd EndAwaitedDecision(AgentCliInFlightCall call, bool proposalsRead,
        IReadOnlyList<AgentWorkbenchProposal>? proposals)
    {
        if (_awaitedDecision is not { } awaited || !ReferenceEquals(EndedAwaitedCall, call))
        {
            return DecisionEnd.NotRead;
        }

        _awaitedDecision = null;
        EndedAwaitedCall = null;
        if (call.ExitCode == 0)
        {
            CloseAfterDecision(awaited.Proposal.PreviewId);
            return DecisionEnd.Stored;
        }

        if (!proposalsRead)
        {
            return DecisionEnd.NotRead;
        }

        if (call.ExitCode is null)
        {
            return DecisionEnd.Unknown;
        }

        var proposal = proposals?.FirstOrDefault(item => item?.PreviewId == awaited.Proposal.PreviewId);
        return proposal switch
        {
            null => DecisionEnd.NotRead,
            { DecisionOutcome: AgentProposalDecisionOutcome.RefusedByStore } => DecisionEnd.Recorded,
            { Status: AgentStoredProposalStatus.Pending or AgentStoredProposalStatus.Superseded } => DecisionEnd.NotStored,
            _ => DecisionEnd.Recorded
        };
    }

    internal static string? GetSentence(DecisionEnd end) => end switch
    {
        DecisionEnd.Unknown => "Studio could not see how this decision ended.",
        DecisionEnd.NotStored => "The decision was not stored.",
        _ => null
    };

    internal enum DecisionEnd
    {
        Stored,
        NotRead,
        Unknown,
        Recorded,
        NotStored
    }

    private sealed record AwaitedDecision(AgentWorkbenchProposal Proposal, Guid OperationId);

    internal void EnterRun(string? runId)
    {
        if (_runId == runId)
        {
            return;
        }

        _runId = runId;
        _reasons.Clear();
        IsReasonOpen = false;
        _pendingProposal = null;
        LeaveRunView();
    }

    // Why: The run library is not another run, so drafts survive, but the page stops listening for completions there.
    internal void LeaveRunView()
    {
        _runningDecisions.Clear();
        _endedCalls.Clear();
        _awaitedDecision = null;
        EndedAwaitedCall = null;
        LeaveRefusal();
        SelectProposal();
    }
}
