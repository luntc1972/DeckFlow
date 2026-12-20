using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;

namespace DeckFlow.Studio.Services.Agent;

internal sealed class NotConnectedAgentConversationService : IAgentConversationService
{
    public Task<AgentWorkbenchResult<AgentConversationSession>> StartSessionAsync(Guid runId,
        AgentWorkbenchOperationContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(AgentWorkbenchResult<AgentConversationSession>.NotConnected(context.OperationId, "This action is not connected to the agent."));

    public Task<AgentWorkbenchResult<AgentConversationJob>> SendMessageAsync(Guid sessionId, string text,
        AgentWorkbenchOperationContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(AgentWorkbenchResult<AgentConversationJob>.NotConnected(context.OperationId, "This action is not connected to the agent."));

    public async IAsyncEnumerable<AgentConversationEvent> StreamEventsAsync(Guid sessionId, long afterSequence,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await Task.CompletedTask;
        yield break;
    }

    public Task<AgentWorkbenchResult> CancelAsync(Guid jobId, CancellationToken cancellationToken = default) =>
        Task.FromResult(AgentWorkbenchResult.NotConnected(Guid.Empty, "This action is not connected to the agent."));
}
