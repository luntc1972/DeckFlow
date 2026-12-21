using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;

namespace DeckFlow.Studio.Services.Agent;

internal sealed class NotConnectedAgentExecutionPolicy : IAgentExecutionPolicy
{
    public AgentAutonomyLevel Level => AgentAutonomyLevel.SupervisedOptimization;

    public bool IsEnforced => false;

    public IReadOnlySet<AgentWorkbenchOperation> GetCapabilities(AgentWorkbenchCaller caller, AgentMode mode, AgentPoolMode pool) =>
        AgentWorkbenchOperationCatalog.Rows.Select(rule => rule.Operation)
            .Where(operation => AgentWorkbenchOperationCatalog.IsAllowed(operation, mode, pool, caller))
            .ToHashSet();
}
