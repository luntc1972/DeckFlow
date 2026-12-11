namespace DeckFlow.Core.Agent;

/// <summary>
/// Typed comparison values and status; qualitative rationale is separate.
/// </summary>
public sealed record AgentMeasuredCriterion
{
    /// <summary>Criterion from the user goal seal.</summary>
    public AgentGoal Goal { get; init; } = new();

    /// <summary>Comparable baseline in the sealed unit, if known.</summary>
    public decimal? Before { get; init; }

    /// <summary>Comparable candidate value in the sealed unit, if known.</summary>
    public decimal? After { get; init; }

    /// <summary>Availability and comparability status.</summary>
    public AgentEvidenceStatus Status { get; init; } = AgentEvidenceStatus.Blocked;

    /// <summary>Supporting comparable evidence.</summary>
    public IReadOnlyList<Guid> EvidenceIds { get; init; } = Array.Empty<Guid>();
}
