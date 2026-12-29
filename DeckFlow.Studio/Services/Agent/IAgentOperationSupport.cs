using DeckFlow.Core.Agent.Workbench;

namespace DeckFlow.Studio.Services.Agent;

/// <summary>Identifies the Workbench operations an adapter implements.</summary>
internal interface IAgentOperationSupport
{
    /// <summary>Returns whether the adapter implements the specified operation.</summary>
    bool Supports(AgentWorkbenchOperation operation);
}
