namespace DeckFlow.Core.Agent;

/// <summary>Projects stored proposals from a run and its preview artifacts.</summary>
internal static class AgentStoredProposalProjector
{
    /// <summary>Loads and orders the proposals in the captured run state.</summary>
    internal static IReadOnlyList<AgentStoredProposal> Project(
        AgentRunState state, Func<string, AgentRevisionPreview> loadPreview) =>
        state.RevisionPreviews.Select(entry =>
        {
            var preview = loadPreview(entry.Value);
            if (preview.Changes is null || preview.Baseline is null || preview.Candidate?.Revision is null || preview.Evaluation is null)
            {
                throw new AgentRunStore.StoreException(AgentErrorCode.StateCorrupt);
            }

            // Re-storing a preview can change its blob hash while keeping its candidate revision ID.
            var (status, decision) = AgentProposalStatusRule.Status(
                state, preview.Changes.BaseRevisionId, preview.Candidate.Revision.RevisionId);
            return new AgentStoredProposal
            {
                PreviewId = entry.Key,
                BlobHash = entry.Value,
                Preview = preview,
                Status = status,
                Decision = decision
            };
        }).OrderBy(proposal => proposal.Preview.Candidate.Revision.CreatedAt)
            .ThenBy(proposal => proposal.PreviewId, StringComparer.Ordinal).ToArray();
}
