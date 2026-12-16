namespace DeckFlow.Core.Agent;

/// <summary>Versions sharing a position in the comparison.</summary>
public sealed record AgentAnalyzeRankingGroup
{
    /// <summary>Evidence relationship between the versions in this group.</summary>
    public required AgentAnalyzeRankingRelation Relation { get; init; }

    /// <summary>Whether model strategic judgments contributed to the order of this group.</summary>
    public required AgentAnalyzeRankingBasis Basis { get; init; }

    /// <summary>Version IDs at this position.</summary>
    public required IReadOnlyList<Guid> VersionIds { get; init; }

    /// <summary>Stored goal evidence supporting this position or its uncertainty.</summary>
    public required IReadOnlyList<Guid> EvidenceIds { get; init; }
}
