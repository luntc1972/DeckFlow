using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;

namespace DeckFlow.Studio.Services.Agent;

internal sealed class NotConnectedAgentProposalService : IAgentProposalService, IAgentOperationSupport
{
    bool IAgentOperationSupport.Supports(AgentWorkbenchOperation operation) => false;

    public Task<AgentWorkbenchResult<AgentProposalPreview>> PreviewAsync(AgentPreviewRequest request,
        AgentWorkbenchOperationContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(AgentWorkbenchResult<AgentProposalPreview>.NotConnected(context.OperationId, AgentWorkbenchMessages.NotConnected));

    public Task<AgentWorkbenchResult> ApplyAsync(Guid runId, AgentProposalViewToken view,
        AgentWorkbenchOperationContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(AgentWorkbenchResult.NotConnected(context.OperationId, AgentWorkbenchMessages.NotConnected));

    public Task<AgentWorkbenchResult> RejectAsync(AgentRejectRequest request,
        AgentWorkbenchOperationContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(AgentWorkbenchResult.NotConnected(context.OperationId, AgentWorkbenchMessages.NotConnected));

    public Task<AgentWorkbenchResult<AgentEvaluationResult>> RollbackAsync(AgentRollbackRequest request,
        AgentWorkbenchOperationContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(AgentWorkbenchResult<AgentEvaluationResult>.NotConnected(context.OperationId, AgentWorkbenchMessages.NotConnected));

    public Task<AgentWorkbenchResult<AgentDeckRevision>> ImportAsync(AgentImportRequest request,
        AgentWorkbenchOperationContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(AgentWorkbenchResult<AgentDeckRevision>.NotConnected(context.OperationId, AgentWorkbenchMessages.NotConnected));

    public Task<AgentWorkbenchResult<AgentAnalyzeResult>> CompareAnalyzeAsync(Guid runId, CancellationToken cancellationToken = default) =>
        Task.FromResult(AgentWorkbenchResult<AgentAnalyzeResult>.NotConnected(Guid.Empty, AgentWorkbenchMessages.NotConnected));

    public Task<AgentWorkbenchResult<AgentObservationResult>> CompareRevisionsAsync(Guid runId, Guid revisionId, Guid againstRevisionId,
        AgentWorkbenchOperationContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(AgentWorkbenchResult<AgentObservationResult>.NotConnected(context.OperationId, AgentWorkbenchMessages.NotConnected));

    public Task<AgentWorkbenchResult<AgentRunOutcome>> FinishAsync(Guid runId,
        AgentWorkbenchOperationContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(AgentWorkbenchResult<AgentRunOutcome>.NotConnected(context.OperationId, AgentWorkbenchMessages.NotConnected));
}
