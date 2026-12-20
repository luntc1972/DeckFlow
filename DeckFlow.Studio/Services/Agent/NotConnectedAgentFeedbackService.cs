using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;

namespace DeckFlow.Studio.Services.Agent;

internal sealed class NotConnectedAgentFeedbackService : IAgentFeedbackService
{
    public Task<AgentWorkbenchResult> RecordFeedbackAsync(AgentFeedbackEntry entry, CancellationToken cancellationToken = default) =>
        Task.FromResult(AgentWorkbenchResult.NotConnected(Guid.Empty, "This action is not connected to the agent."));
}
