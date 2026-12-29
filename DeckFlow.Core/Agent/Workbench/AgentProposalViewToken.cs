namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Identifies the proposal and run revision shown to the owner at decision time.</summary>
/// <param name="PreviewId">The stored preview identifier.</param>
/// <param name="PreviewBlobHash">The content hash of the shown preview, if available.</param>
/// <param name="CurrentRevisionId">The current revision identifier shown to the owner.</param>
public sealed record AgentProposalViewToken(AgentPreviewId PreviewId, string? PreviewBlobHash, Guid CurrentRevisionId);
