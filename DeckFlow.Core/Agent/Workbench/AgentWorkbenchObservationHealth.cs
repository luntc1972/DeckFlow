namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Projects the four observation health fields in envelope status.</summary>
public sealed record AgentWorkbenchObservationHealth
{
    /// <summary>Gets the CLI tool name.</summary>
    public required string Tool { get; init; }

    /// <summary>Gets the evidence source.</summary>
    public AgentProvider Source { get; init; }

    /// <summary>Gets the reported evidence status.</summary>
    public AgentEvidenceStatus Status { get; init; }

    /// <summary>Gets the observation timestamp.</summary>
    public DateTimeOffset ObservedAt { get; init; }
}
