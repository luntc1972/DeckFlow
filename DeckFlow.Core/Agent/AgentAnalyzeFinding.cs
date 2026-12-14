namespace DeckFlow.Core.Agent;

/// <summary>A diagnosis, trade-off, or uncertainty supported by stored evidence when available.</summary>
public sealed record AgentAnalyzeFinding
{
    /// <summary>Version affected by the finding.</summary>
    public required Guid VersionId { get; init; }

    /// <summary>Explanation of the observation or uncertainty.</summary>
    public required string Reason { get; init; }

    /// <summary>Stored observation IDs supporting the finding.</summary>
    public required IReadOnlyList<Guid> EvidenceIds { get; init; }

    /// <summary>Other version involved in a comparative finding.</summary>
    public Guid? ComparedToVersionId { get; init; }
}
