namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Projects envelope status, including after failed operations that opened a run.</summary>
public sealed record AgentRunStatusSummary
{
    /// <summary>Gets the state reported by the envelope.</summary>
    public required AgentWorkbenchRunState State { get; init; }

    /// <summary>Gets the current revision ID.</summary>
    public required Guid CurrentRevisionId { get; init; }

    /// <summary>Gets the finalized selection, if any.</summary>
    public Guid? SelectedRevisionId { get; init; }

    /// <summary>Gets the sealed deadline.</summary>
    public required DateTimeOffset Deadline { get; init; }

    /// <summary>Gets the current budget snapshot.</summary>
    public required AgentBudgetSnapshot Budget { get; init; }

    /// <summary>Gets enabled flag keys in envelope order.</summary>
    public IReadOnlyList<string> EnabledFlags { get; init; } = [];

    /// <summary>Gets the number of cached observations.</summary>
    public int CachedObservationCount { get; init; }

    /// <summary>Gets the projected observation health entries.</summary>
    public IReadOnlyList<AgentWorkbenchObservationHealth> ObservationHealth { get; init; } = [];

    /// <summary>Gets the requirements without verified satisfaction.</summary>
    public IReadOnlyList<AgentUnmetRequirement> UnmetRequirements { get; init; } = [];

    /// <summary>Gets the non-Passed gates if an evaluation is available.</summary>
    public IReadOnlyList<AgentEvaluationGate>? UnverifiedGates { get; init; }
}
