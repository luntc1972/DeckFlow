namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Describes one stored run in a listing.</summary>
public sealed record AgentRunSummary
{
    /// <summary>Gets the stored run ID.</summary>
    public required Guid RunId { get; init; }

    /// <summary>Gets an optional display name. The store currently provides none.</summary>
    public string? DisplayName { get; init; }

    /// <summary>Gets commander names if available from the stored catalog blob.</summary>
    public IReadOnlyList<string>? CommanderNames { get; init; }

    /// <summary>Gets the stored run mode.</summary>
    public required AgentMode Mode { get; init; }

    /// <summary>Gets the sealed pool mode.</summary>
    public required AgentPoolMode Pool { get; init; }

    /// <summary>Gets the run state.</summary>
    public required AgentWorkbenchRunState State { get; init; }

    /// <summary>Gets the current revision ID.</summary>
    public required Guid CurrentRevisionId { get; init; }

    /// <summary>Gets the sealed run start time, if recorded.</summary>
    public DateTimeOffset? StartedAt { get; init; }

    /// <summary>Gets the stored run UpdatedAt timestamp.</summary>
    public DateTimeOffset LastActivity { get; init; }
}
