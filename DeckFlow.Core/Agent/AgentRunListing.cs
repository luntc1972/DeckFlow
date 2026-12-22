using DeckFlow.Core.Agent.Workbench;

namespace DeckFlow.Core.Agent;

/// <summary>Contains the results of listing committed agent runs.</summary>
public sealed record AgentRunListing
{
    /// <summary>Gets the status of the listing.</summary>
    public required AgentRunReadStatus Status { get; init; }

    /// <summary>Gets the summaries of readable runs.</summary>
    public IReadOnlyList<AgentRunSummary> Runs { get; init; } = [];

    /// <summary>Gets the folders skipped during listing.</summary>
    public IReadOnlyList<AgentRunFolderSkip> Skipped { get; init; } = [];
}
