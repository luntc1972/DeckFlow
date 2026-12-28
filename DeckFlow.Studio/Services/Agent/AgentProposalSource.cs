using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;

namespace DeckFlow.Studio.Services.Agent;

internal sealed record AgentProposalSource(
    AgentProposalPreview Preview,
    AgentRevisionChangeSet Changes,
    IReadOnlyDictionary<Guid, string> CardNames,
    string? BlobHash,
    AgentStoredProposalStatus Status,
    AgentRunDecision? Decision)
{
    internal static AgentProposalSource FromStored(AgentStoredProposal stored, IReadOnlyDictionary<Guid, string> cardNames)
    {
        AgentPreviewId.TryParse(stored.PreviewId, out var id);
        return new(new AgentProposalPreview
        {
            PreviewId = id,
            BaseRevisionId = stored.BaseRevisionId,
            CandidateRevisionId = stored.CandidateRevisionId,
            Evaluation = stored.Preview.Evaluation,
            QualitativeJudgment = AgentPreviewJudgments.From(stored.Preview.Evaluation),
            Rationale = stored.Preview.Rationale?.Text
        }, stored.Preview.Changes, cardNames, stored.BlobHash, stored.Status, stored.Decision);
    }
}
