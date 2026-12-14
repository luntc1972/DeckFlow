namespace DeckFlow.Core.Agent;

/// <summary>Lineage and snapshot reference for a version in an analyze run.</summary>
public sealed record AgentAnalyzeVersion
{
    /// <summary>Gets the revision identifier of this version.</summary>
    public Guid VersionId { get; init; }

    /// <summary>Gets the revision identifier of the version this snapshot was derived from.</summary>
    public Guid ParentVersionId { get; init; }

    /// <summary>Gets the content hash of this version's deck snapshot.</summary>
    public string BlobHash { get; init; } = string.Empty;

    /// <summary>Gets how this version entered the run.</summary>
    public AgentAnalyzeVersionSource Source { get; init; }

    /// <summary>Gets the number of parent hops to the initial revision.</summary>
    public int Depth { get; init; }
}
