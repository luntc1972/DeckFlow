using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;

namespace DeckFlow.Studio.Services.Agent;

internal sealed class NotConnectedAgentObservationService : IAgentObservationService
{
    public Task<AgentWorkbenchResult<AgentObservationResult>> ObserveAsync(AgentObserveRequest request,
        AgentWorkbenchOperationContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(AgentWorkbenchResult<AgentObservationResult>.NotConnected(context.OperationId, "This action is not connected to the agent."));

    public Task<AgentWorkbenchResult<AgentObservationResult>> DiscoverAsync(AgentDiscoverRequest request,
        AgentWorkbenchOperationContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(AgentWorkbenchResult<AgentObservationResult>.NotConnected(context.OperationId, "This action is not connected to the agent."));
}
