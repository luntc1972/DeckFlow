namespace DeckFlow.Core.Agent;

/// <summary>
/// Immutable decision log entry with explicit revision and evidence lineage.
/// </summary>
public sealed record AgentDecision
{
    /// <summary>Unique decision identifier.</summary>
    public Guid DecisionId { get; init; }

    /// <summary>Decision type.</summary>
    public AgentDecisionKind Kind { get; init; }

    /// <summary>Decision outcome.</summary>
    public AgentDecisionOutcome Outcome { get; init; }

    /// <summary>Expected base revision for the decision.</summary>
    public Guid BaseRevisionId { get; init; }

    /// <summary>Candidate or rollback target revision, if applicable.</summary>
    public Guid? CandidateRevisionId { get; init; }

    /// <summary>P0 intent revision used in the decision.</summary>
    public Guid IntentRevisionId { get; init; }

    /// <summary>Decision time.</summary>
    public DateTimeOffset DecidedAt { get; init; }

    /// <summary>Decision or rationale author, not a hard-gate override.</summary>
    public AgentAuthority AuthoredBy { get; init; }

    /// <summary>Evidence used by the decision.</summary>
    public IReadOnlyList<Guid> EvidenceIds { get; init; } = Array.Empty<Guid>();

    /// <summary>Typed measured comparisons.</summary>
    public IReadOnlyList<AgentMeasuredCriterion> Measurements { get; init; } = Array.Empty<AgentMeasuredCriterion>();

    /// <summary>Separately labelled qualitative rationale.</summary>
    public string? StrategicRationale { get; init; }

    /// <summary>Documented strategic benefit.</summary>
    public string? Benefit { get; init; }

    /// <summary>Documented regression.</summary>
    public string? Regression { get; init; }

    /// <summary>Explicit remaining uncertainty.</summary>
    public string? Uncertainty { get; init; }

    /// <summary>Sealed goal priority motivating the trade-off.</summary>
    public int? TradeoffPriority { get; init; }

    /// <summary>Hard gate failures, never overridden by rationale.</summary>
    public IReadOnlyList<AgentErrorCode> BlockingErrors { get; init; } = Array.Empty<AgentErrorCode>();
}
