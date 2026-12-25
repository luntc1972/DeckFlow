namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Combines the status command data with envelope status and sealed run settings.</summary>
public sealed record AgentRunStatus
{
    /// <summary>Gets the run ID from the envelope.</summary>
    public required Guid RunId { get; init; }

    /// <summary>Gets the stored run mode.</summary>
    public required AgentMode Mode { get; init; }

    /// <summary>Gets the sealed pool mode from stored run state.</summary>
    public required AgentPoolMode Pool { get; init; }

    /// <summary>Gets the sealed knowledge source from stored run state.</summary>
    public required AgentProvider KnowledgeSource { get; init; }

    /// <summary>Gets the sealed constraints when the stored run state was readable.</summary>
    public AgentConstraints? Constraints { get; init; }

    /// <summary>Gets the goal summaries.</summary>
    public IReadOnlyList<AgentRunGoalSummary> Goals { get; init; } = [];

    /// <summary>Gets the revision represented by the decklist.</summary>
    public required Guid DecklistRevisionId { get; init; }

    /// <summary>Gets the current decklist.</summary>
    public IReadOnlyList<AgentRunDeckEntry> Decklist { get; init; } = [];

    /// <summary>Gets the validity of sealed goldfish settings.</summary>
    public required AgentRunGoldfishStatus Goldfish { get; init; }

    /// <summary>Gets the envelope status.</summary>
    public required AgentRunStatusSummary Status { get; init; }
}
