namespace DeckFlow.Core.Agent;

/// <summary>Origin and parent of an indexed analyze version.</summary>
public sealed record AgentAnalyzeLineage
{
    /// <summary>Version in the lineage.</summary>
    public required Guid VersionId { get; init; }

    /// <summary>Parent version, or null for the initial version.</summary>
    public Guid? ParentVersionId { get; init; }

    /// <summary>Origin of a derived version, or null for the initial version.</summary>
    public AgentAnalyzeVersionSource? Source { get; init; }
}
