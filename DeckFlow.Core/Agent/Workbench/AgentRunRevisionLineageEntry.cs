namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Describes one revision in the run history.</summary>
public sealed record AgentRunRevisionLineageEntry
{
    /// <summary>Gets the stored revision ID.</summary>
    public required Guid RevisionId { get; init; }

    /// <summary>Gets the parent revision ID, if any.</summary>
    public Guid? ParentRevisionId { get; init; }

    /// <summary>Gets the revision creation timestamp.</summary>
    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>Gets the revision label as untrusted text.</summary>
    public string? Label { get; init; }

    /// <summary>Gets the rationale as untrusted text.</summary>
    public string? Rationale { get; init; }

    /// <summary>Gets whether the revision belongs to the selected lineage.</summary>
    public bool IsInSelectedLineage { get; init; }
}
