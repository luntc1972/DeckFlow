namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Describes the card identity stored under a canonical ID in the run spec.</summary>
public sealed record AgentWorkbenchCardIdentity
{
    /// <summary>Gets the canonical card name.</summary>
    public required string Name { get; init; }
}
