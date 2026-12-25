using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;

namespace DeckFlow.Studio.Services.Agent;

internal sealed class NotConnectedAgentRunService : IAgentRunService
{
    public Task<AgentWorkbenchResult<AgentRunSpecDraft>> DraftRunSpecAsync(AgentDraftRunSpecRequest request,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(AgentWorkbenchResult<AgentRunSpecDraft>.NotConnected(Guid.Empty, AgentWorkbenchMessages.NotConnected));

    public Task<AgentRunInitializationResult> InitializeAsync(AgentInitializeRunRequest request,
        AgentWorkbenchOperationContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(new AgentRunInitializationResult(AgentRunInitializationKind.NotCreated, null,
            AgentWorkbenchOutcome.NotConnected, AgentWorkbenchMessages.NotConnected, context.OperationId, false));

    public Task<AgentWorkbenchResult<AgentRunStatus>> GetStatusAsync(Guid runId, CancellationToken cancellationToken = default) =>
        Task.FromResult(AgentWorkbenchResult<AgentRunStatus>.NotConnected(Guid.Empty, AgentWorkbenchMessages.NotConnected));

    public Task<AgentWorkbenchResult<IReadOnlyList<AgentRunSummary>>> ListRunsAsync(AgentRunListFilter filter,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(AgentWorkbenchResult<IReadOnlyList<AgentRunSummary>>.NotConnected(Guid.Empty, AgentWorkbenchMessages.NotConnected));

    public Task<AgentWorkbenchResult<IReadOnlyList<AgentRunRevisionLineageEntry>>> GetRevisionHistoryAsync(Guid runId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(AgentWorkbenchResult<IReadOnlyList<AgentRunRevisionLineageEntry>>.NotConnected(Guid.Empty, AgentWorkbenchMessages.NotConnected));

    public Task<AgentWorkbenchResult<AgentRunOutcome>> GetOutcomeAsync(Guid runId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(AgentWorkbenchResult<AgentRunOutcome>.NotConnected(Guid.Empty, AgentWorkbenchMessages.NotConnected));

    public Task<AgentWorkbenchResult<AgentRunRevisionDetail>> GetRevisionAsync(Guid runId, Guid revisionId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(AgentWorkbenchResult<AgentRunRevisionDetail>.NotConnected(Guid.Empty, AgentWorkbenchMessages.NotConnected));
}
