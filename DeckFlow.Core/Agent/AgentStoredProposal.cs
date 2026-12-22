namespace DeckFlow.Core.Agent;

/// <summary>A committed revision preview with its current decision status.</summary>
/// <remarks>Untrusted text fields, including decision rationale, must be rendered encoded.</remarks>
public sealed record AgentStoredProposal
{
    /// <summary>Gets the stored preview identifier.</summary>
    public required string PreviewId { get; init; }

    /// <summary>Gets the content hash of the stored preview.</summary>
    public required string BlobHash { get; init; }

    /// <summary>Gets the stored preview and its evidence.</summary>
    public required AgentRevisionPreview Preview { get; init; }

    /// <summary>Gets the proposal's current disposition.</summary>
    public required AgentStoredProposalStatus Status { get; init; }

    /// <summary>Gets the last apply or reject decision for the candidate, if present.</summary>
    public AgentRunDecision? Decision { get; init; }

    /// <summary>Gets the revision the proposal was based on.</summary>
    public Guid BaseRevisionId => Preview.Changes.BaseRevisionId;

    /// <summary>Gets the revision the proposal would apply.</summary>
    public Guid CandidateRevisionId => Preview.Candidate.Revision.RevisionId;
}
