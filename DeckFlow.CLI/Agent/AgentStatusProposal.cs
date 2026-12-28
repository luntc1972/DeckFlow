using DeckFlow.Core.Agent;

namespace DeckFlow.CLI.Agent;

/// <summary>Describes a stored proposal in the agent status response.</summary>
internal sealed record AgentStatusProposal(
    string PreviewId,
    Guid BaseRevisionId,
    Guid CandidateRevisionId,
    AgentStoredProposalStatus Status,
    AgentStatusProposal.RecordedDecision? Decision)
{
    /// <summary>Projects a proposal and its recorded decision for the CLI.</summary>
    internal static AgentStatusProposal FromStored(AgentStoredProposal proposal)
    {
        var decision = proposal.Decision;
        return new AgentStatusProposal(
            proposal.PreviewId,
            proposal.BaseRevisionId,
            proposal.CandidateRevisionId,
            proposal.Status,
            decision is null ? null : new RecordedDecision(
                decision.Operation,
                decision.RecordedAt,
                decision.RefusalCode,
                decision.Rationale is { } reason
                    ? new AgentUntrustedText { Text = reason, OriginalLength = reason.Length }
                    : null));
    }

    /// <summary>Describes the recorded proposal decision and its optional untrusted rationale.</summary>
    internal sealed record RecordedDecision(
        AgentOperation Operation,
        DateTimeOffset RecordedAt,
        AgentErrorCode? RefusalCode,
        AgentUntrustedText? Rationale);
}
