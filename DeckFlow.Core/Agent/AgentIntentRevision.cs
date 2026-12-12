namespace DeckFlow.Core.Agent;

/// <summary>
/// Revision-linked P0 hypotheses; user-confirmed intent remains in the run seal.
/// </summary>
public sealed record AgentIntentRevision
{
    /// <summary>Unique P0 intent revision identifier.</summary>
    public Guid RevisionId { get; init; }

    /// <summary>Prior intent revision, if any.</summary>
    public Guid? BaseRevisionId { get; init; }

    /// <summary>Deck revision against which this intent was inferred.</summary>
    public Guid DeckRevisionId { get; init; }

    /// <summary>Inferred card intent, never replacement user intent.</summary>
    public IReadOnlyList<AgentCardIntent> InferredIntents { get; init; } = Array.Empty<AgentCardIntent>();

    /// <summary>An evolving strategy hypothesis, not a P1 strategic profile.</summary>
    public string? StrategyHypothesis { get; init; }

    /// <summary>Evidence-based reason for the revision.</summary>
    public string Reason { get; init; } = string.Empty;

    /// <summary>Evidence supporting the change.</summary>
    public IReadOnlyList<Guid> EvidenceIds { get; init; } = Array.Empty<Guid>();
}
