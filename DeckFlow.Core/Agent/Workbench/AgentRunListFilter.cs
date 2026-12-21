namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Filters stored runs by mode and state.</summary>
public sealed record AgentRunListFilter
{
    /// <summary>Gets the requested mode, if any.</summary>
    public AgentMode? Mode { get; init; }

    /// <summary>Gets the requested state, if any.</summary>
    public AgentWorkbenchRunState? State { get; init; }
}
