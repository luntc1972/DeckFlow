using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.Models.Agent;

namespace DeckFlow.Studio.Services.Agent;

/// <summary>Keeps the owner's decision state for the run shown on the page.</summary>
internal sealed class AgentDecisionViewState
{
    private readonly Dictionary<string, string> _reasons = new(StringComparer.Ordinal);
    private string? _runId;
    private AgentWorkbenchProposal? _clickedProposal;

    internal bool IsReasonOpen { get; set; }

    internal bool IsClosed { get; private set; }

    internal void KeepRefusedProposal(AgentWorkbenchProposal proposal) => _clickedProposal = proposal;

    internal AgentWorkbenchProposal? GetRefusedProposal(AgentDecisionRefusal refusal, AgentWorkbenchProposal? storedProposal) =>
        _clickedProposal is { } clicked && clicked.PreviewId == refusal.PreviewId.Value ? clicked : storedProposal;

    internal void LeaveRefusal() => _clickedProposal = null;

    internal void Close() => IsClosed = true;

    internal void SelectProposal() => IsClosed = false;

    internal string GetReason(string? previewId) =>
        previewId is null ? string.Empty : _reasons.GetValueOrDefault(previewId, string.Empty);

    internal void SetReason(string previewId, string reason) => _reasons[previewId] = reason;

    internal void EndDecision(AgentWorkbenchProposal proposal, AgentWorkbenchResult result)
    {
        if (result.Outcome == AgentWorkbenchOutcome.Succeeded)
        {
            _reasons.Remove(proposal.PreviewId);
        }
    }

    internal void EnterRun(string runId)
    {
        if (_runId == runId)
        {
            return;
        }

        _runId = runId;
        _reasons.Clear();
        IsReasonOpen = false;
        LeaveRefusal();
        IsClosed = false;
    }
}
