namespace DeckFlow.Core.Agent;

/// <summary>An evaluated change set stored independently of the active revision history.</summary>
public sealed record AgentRevisionPreview
{
    /// <summary>Gets the normalized change-set hash used to identify the preview.</summary>
    public required string Id { get; init; }

    /// <summary>Gets the exact change set.</summary>
    public required AgentRevisionChangeSet Changes { get; init; }

    /// <summary>Gets the bounded untrusted rationale supplied by the proposer.</summary>
    public AgentUntrustedText? Rationale { get; init; }

    /// <summary>Gets the baseline snapshot, validation and evidence.</summary>
    public required AgentEvaluationRevision Baseline { get; init; }

    /// <summary>Gets the candidate snapshot, validation and evidence.</summary>
    public required AgentEvaluationRevision Candidate { get; init; }

    /// <summary>Gets the policy disposition of the candidate relative to the baseline.</summary>
    public required AgentEvaluationResult Evaluation { get; init; }
}
