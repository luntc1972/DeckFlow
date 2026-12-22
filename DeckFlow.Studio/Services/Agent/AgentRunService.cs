using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using Microsoft.Extensions.Logging;

namespace DeckFlow.Studio.Services.Agent;

/// <summary>Reads the Workbench run library from the host run store.</summary>
/// <param name="reader">The reader for committed run state.</param>
/// <param name="logger">The logger for skipped run folders.</param>
internal sealed class AgentRunService(AgentRunStoreReader reader, ILogger<AgentRunService> logger) : IAgentRunService
{
    /// <inheritdoc />
    public Task<AgentWorkbenchResult<AgentRunSpecDraft>> DraftRunSpecAsync(AgentDraftRunSpecRequest request,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(AgentWorkbenchResult<AgentRunSpecDraft>.ExecutionFailure(Guid.NewGuid(), AgentWorkbenchMessages.NotAvailableYet));

    /// <inheritdoc />
    public Task<AgentWorkbenchResult<AgentRunStatus>> InitializeAsync(AgentInitializeRunRequest request,
        AgentWorkbenchOperationContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(AgentWorkbenchResult<AgentRunStatus>.ExecutionFailure(context.OperationId, AgentWorkbenchMessages.NotAvailableYet));

    /// <inheritdoc />
    public Task<AgentWorkbenchResult<AgentRunStatus>> GetStatusAsync(Guid runId, CancellationToken cancellationToken = default) =>
        Task.FromResult(AgentWorkbenchResult<AgentRunStatus>.ExecutionFailure(Guid.NewGuid(), AgentWorkbenchMessages.NotAvailableYet));

    /// <inheritdoc />
    public Task<AgentWorkbenchResult<IReadOnlyList<AgentRunSummary>>> ListRunsAsync(AgentRunListFilter filter,
        CancellationToken cancellationToken = default)
    {
        var operationId = Guid.NewGuid();
        var listing = reader.ListRuns();
        foreach (var skipped in listing.Skipped)
        {
            logger.LogInformation("Skipped run folder {RunFolder}: {Reason}", skipped.FolderName, skipped.Reason);
        }

        if (listing.Status != AgentRunReadStatus.Ok)
        {
            return Task.FromResult(AgentWorkbenchResult<IReadOnlyList<AgentRunSummary>>.ExecutionFailure(
                operationId, AgentWorkbenchMessages.RunFolderUnreadable));
        }

        var runs = listing.Runs.Where(run =>
            (filter.Mode is null || run.Mode == filter.Mode) &&
            (filter.State is null || run.State == filter.State)).ToArray();
        return Task.FromResult(AgentWorkbenchResult<IReadOnlyList<AgentRunSummary>>.Succeeded(operationId, runs, "Loaded runs."));
    }

    /// <inheritdoc />
    public Task<AgentWorkbenchResult<IReadOnlyList<AgentRunRevisionLineageEntry>>> GetRevisionHistoryAsync(Guid runId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(AgentWorkbenchResult<IReadOnlyList<AgentRunRevisionLineageEntry>>.ExecutionFailure(
            Guid.NewGuid(), AgentWorkbenchMessages.NotAvailableYet));

    /// <inheritdoc />
    public Task<AgentWorkbenchResult<AgentRunRevisionDetail>> GetRevisionAsync(Guid runId, Guid revisionId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(AgentWorkbenchResult<AgentRunRevisionDetail>.ExecutionFailure(Guid.NewGuid(), AgentWorkbenchMessages.NotAvailableYet));
}
