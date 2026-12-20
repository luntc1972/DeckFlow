namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Carries a preview evaluation and supporting judgment.</summary>
public sealed record AgentProposalPreview
{
    /// <summary>Gets the stored preview ID.</summary>
    public required AgentPreviewId PreviewId { get; init; }

    /// <summary>Gets the base revision ID.</summary>
    public required Guid BaseRevisionId { get; init; }

    /// <summary>Gets the proposed revision ID.</summary>
    public required Guid CandidateRevisionId { get; init; }

    /// <summary>Gets the gates, goals, and decision.</summary>
    public required AgentEvaluationResult Evaluation { get; init; }

    /// <summary>Gets the judgments projected by the CLI.</summary>
    public IReadOnlyList<AgentPreviewQualitativeJudgment> QualitativeJudgment { get; init; } = [];

    /// <summary>Gets the reported rationale as untrusted text.</summary>
    public string? Rationale { get; init; }

    /// <summary>Gets the authoritative replay indicator when available. UI behavior must not depend on it.</summary>
    public bool? IsReplay { get; init; }
}
