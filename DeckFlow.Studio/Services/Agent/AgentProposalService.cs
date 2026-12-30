using System.Text;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using Microsoft.Extensions.Logging;

namespace DeckFlow.Studio.Services.Agent;

/// <summary>Sends decisions for stored proposals to the agent CLI.</summary>
internal sealed class AgentProposalService(
    AgentProposalDecisionGuard guard,
    IAgentCliRunner runner,
    AgentCliFailureRecorder failureRecorder,
    ILogger<AgentProposalService> logger) : IAgentProposalService, IAgentOperationSupport
{
    internal const string UnconfirmedDecisionMessage =
        "Studio could not confirm the result. Load the run again to see whether the decision was stored.";

    private readonly NotConnectedAgentProposalService _notConnected = new();

    bool IAgentOperationSupport.Supports(AgentWorkbenchOperation operation) =>
        operation is AgentWorkbenchOperation.Apply or AgentWorkbenchOperation.Reject;

    /// <inheritdoc />
    public Task<AgentWorkbenchResult> ApplyAsync(Guid runId, AgentProposalViewToken view,
        AgentWorkbenchOperationContext context, CancellationToken cancellationToken = default) =>
        DecideAsync(runId, view, context, cancellationToken);

    /// <inheritdoc />
    public Task<AgentWorkbenchResult> RejectAsync(AgentRejectRequest request,
        AgentWorkbenchOperationContext context, CancellationToken cancellationToken = default) =>
        DecideAsync(request.RunId, request.View, context, cancellationToken, request);

    private async Task<AgentWorkbenchResult> DecideAsync(Guid runId, AgentProposalViewToken view,
        AgentWorkbenchOperationContext context, CancellationToken cancellationToken, AgentRejectRequest? rejection = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var operationId = context.OperationId;
        var validationError = context.Validate() ?? rejection?.Validate();
        if (validationError is not null)
        {
            return AgentWorkbenchResult.MalformedInput(operationId, validationError);
        }

        // Why: ADR 0012 requires the adapter boundary to validate the caller.
        if (context.Caller != AgentWorkbenchCaller.Owner)
        {
            return AgentWorkbenchResult.MalformedInput(operationId, "Proposal decisions require the owner caller.");
        }

        if (runId == Guid.Empty || view is null || view.PreviewId.Value is not { } previewId || view.CurrentRevisionId == Guid.Empty)
        {
            return AgentWorkbenchResult.MalformedInput(operationId, "Check the inputs for this proposal decision.");
        }

        if (rejection is not null && !CanPassRationale(rejection.Rationale))
        {
            return AgentWorkbenchResult.MalformedInput(operationId, "Reject rationale contains an invalid character.");
        }

        if (guard.Check(runId, view, operationId, accept: rejection is null) is { } refusal)
        {
            return refusal;
        }

        cancellationToken.ThrowIfCancellationRequested();
        var invocation = rejection is null
            ? AgentCliCommands.Apply(runId, previewId, view.PreviewBlobHash!, operationId)
            : AgentCliCommands.Reject(runId, previewId, view.PreviewBlobHash!, rejection.Rationale, operationId);
        AgentCliRunResult run;
        try
        {
            run = await runner.RunAsync(invocation, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning("Proposal {Command} failed for run {RunId} with exception type {ExceptionType}.",
                invocation.ExpectedCommand, runId, exception.GetType().Name);
            return AgentWorkbenchResult.ExecutionFailure(operationId, UnconfirmedDecisionMessage);
        }

        if (run.Completion == AgentCliCompletion.AlreadyRunning)
        {
            return AgentWorkbenchResult.Rejected(operationId, AgentProposalDecisionGuard.OtherDecisionRunning, null);
        }

        if (run.Completion == AgentCliCompletion.StillRunning)
        {
            return AgentWorkbenchResult.TimedOut(operationId,
                "The decision is still running. This page shows the result as soon as it is stored.") with
            { ErrorCode = null };
        }

        var parse = AgentCliEnvelopeParser.Parse(run, invocation);
        var mapped = AgentCliOutcomeMapper.Map(parse, run.ExitCode);
        var envelope = parse.Envelope;
        var wrongPreview = envelope is not null && (envelope.Ok || envelope.PreviewId is not null)
            && !string.Equals(envelope.PreviewId, previewId, StringComparison.Ordinal);
        if (wrongPreview)
        {
            mapped = new(AgentWorkbenchOutcome.ExecutionFailure, null);
        }

        var schemaVersion = envelope?.SchemaVersion;
        var summary = !wrongPreview && envelope?.Status is { } block ? AgentStatusEnvelopeReader.ReadStatusSummary(block) : null;

        if (mapped.Outcome == AgentWorkbenchOutcome.Succeeded)
        {
            return AgentWorkbenchResult.Succeeded(operationId,
                rejection is null ? "Accepted the proposal." : "Rejected the proposal.", summary, schemaVersion);
        }

        var failure = failureRecorder.Record(invocation, run, parse, mapped,
            () => wrongPreview ? "The CLI reply did not identify the requested proposal." : null);
        if (mapped.ErrorCode is AgentErrorCode.StaleRevision or AgentErrorCode.ProposalAlreadyDecided)
        {
            var updated = guard.Check(runId, view, operationId, accept: rejection is null, checkInFlight: false);
            if (updated is { Outcome: AgentWorkbenchOutcome.Stale } or { ErrorCode: AgentErrorCode.ProposalAlreadyDecided })
            {
                return updated with { Status = summary, SchemaVersion = schemaVersion };
            }
        }

        return new AgentWorkbenchResult
        {
            OperationId = operationId,
            Outcome = mapped.Outcome,
            ErrorCode = mapped.ErrorCode,
            Message = failure.Sentence,
            Status = summary,
            SchemaVersion = schemaVersion
        };
    }

    private static bool CanPassRationale(string rationale)
    {
        for (var index = 0; index < rationale.Length;)
        {
            if (rationale[index] == '\0' || !Rune.TryGetRuneAt(rationale, index, out var rune))
            {
                return false;
            }

            index += rune.Utf16SequenceLength;
        }

        return true;
    }

    /// <inheritdoc />
    public Task<AgentWorkbenchResult<AgentProposalPreview>> PreviewAsync(AgentPreviewRequest request,
        AgentWorkbenchOperationContext context, CancellationToken cancellationToken = default) =>
        _notConnected.PreviewAsync(request, context, cancellationToken);

    /// <inheritdoc />
    public Task<AgentWorkbenchResult<AgentEvaluationResult>> RollbackAsync(AgentRollbackRequest request,
        AgentWorkbenchOperationContext context, CancellationToken cancellationToken = default) =>
        _notConnected.RollbackAsync(request, context, cancellationToken);

    /// <inheritdoc />
    public Task<AgentWorkbenchResult<AgentDeckRevision>> ImportAsync(AgentImportRequest request,
        AgentWorkbenchOperationContext context, CancellationToken cancellationToken = default) =>
        _notConnected.ImportAsync(request, context, cancellationToken);

    /// <inheritdoc />
    public Task<AgentWorkbenchResult<AgentAnalyzeResult>> CompareAnalyzeAsync(Guid runId,
        CancellationToken cancellationToken = default) =>
        _notConnected.CompareAnalyzeAsync(runId, cancellationToken);

    /// <inheritdoc />
    public Task<AgentWorkbenchResult<AgentObservationResult>> CompareRevisionsAsync(Guid runId, Guid revisionId,
        Guid againstRevisionId, AgentWorkbenchOperationContext context, CancellationToken cancellationToken = default) =>
        _notConnected.CompareRevisionsAsync(runId, revisionId, againstRevisionId, context, cancellationToken);

    /// <inheritdoc />
    public Task<AgentWorkbenchResult<AgentRunOutcome>> FinishAsync(Guid runId,
        AgentWorkbenchOperationContext context, CancellationToken cancellationToken = default) =>
        _notConnected.FinishAsync(runId, context, cancellationToken);
}
