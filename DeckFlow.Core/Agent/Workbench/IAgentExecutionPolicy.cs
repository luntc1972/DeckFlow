namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Reports available capabilities and enforcement (design section 5).</summary>
/// <remarks>Enforcement belongs at the runner or adapter boundary. There is no separate CLI verb.</remarks>
public interface IAgentExecutionPolicy
{
    /// <summary>Gets the configured autonomy level.</summary>
    AgentAutonomyLevel Level { get; }

    /// <summary>Gets whether the runner boundary actually enforces the reported policy.</summary>
    /// <remarks>Report false until the boundary enforces it. Never advertise an unenforced approval guarantee.</remarks>
    bool IsEnforced { get; }

    /// <summary>Reports the operations available to this caller, mode, and pool.</summary>
    IReadOnlySet<AgentWorkbenchOperation> GetCapabilities(AgentWorkbenchCaller caller, AgentMode mode, AgentPoolMode pool);
}
