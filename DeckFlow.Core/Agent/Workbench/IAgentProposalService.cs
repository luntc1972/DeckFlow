namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Provides revision and Analyze operations for a Workbench run (design C and F).</summary>
/// <remarks>Adapters reject empty run, revision, and operation IDs and default preview IDs.</remarks>
public interface IAgentProposalService
{
    /// <summary>Evaluates a change set using <c>agent preview</c> (design C).</summary>
    Task<AgentWorkbenchResult<AgentProposalPreview>> PreviewAsync(AgentPreviewRequest request,
        AgentWorkbenchOperationContext context, CancellationToken cancellationToken = default);

    /// <summary>Applies a stored preview using <c>agent apply</c> (design C and F).</summary>
    /// <remarks>
    /// A green badge is not authorization. Apply can still return StaleRevision, RevisionRejected,
    /// RevisionEvidenceMissing, or RevisionExplorationOnly.
    /// </remarks>
    Task<AgentWorkbenchResult> ApplyAsync(Guid runId, AgentProposalViewToken view,
        AgentWorkbenchOperationContext context, CancellationToken cancellationToken = default);

    /// <summary>Records a rejection of the shown proposal using free <c>agent reject</c> (design C).</summary>
    /// <remarks>Validate and pass the raw rationale unchanged, including leading and trailing whitespace.</remarks>
    Task<AgentWorkbenchResult> RejectAsync(AgentRejectRequest request,
        AgentWorkbenchOperationContext context, CancellationToken cancellationToken = default);

    /// <summary>Restores an ancestor using <c>agent rollback</c> (design C).</summary>
    /// <remarks>
    /// Without authorization the store reserves one Proposal and applies budget and deadline checks.
    /// A valid owner authorization skips the reservation and budget and deadline checks.
    /// </remarks>
    Task<AgentWorkbenchResult<AgentEvaluationResult>> RollbackAsync(AgentRollbackRequest request,
        AgentWorkbenchOperationContext context, CancellationToken cancellationToken = default);

    /// <summary>Imports an Analyze version using owner-only <c>agent import</c> (design C).</summary>
    /// <remarks>
    /// The Owner caller supplies authorization. The adapter computes the hash of the deck body and
    /// writes the authorization file. Import charges one Proposal and another Observation if goal
    /// measurement is reserved. Import can commit a version before measurement fails. After a failed
    /// import, refresh status and revision history.
    /// </remarks>
    Task<AgentWorkbenchResult<AgentDeckRevision>> ImportAsync(AgentImportRequest request,
        AgentWorkbenchOperationContext context, CancellationToken cancellationToken = default);

    /// <summary>Compares Analyze versions using free <c>agent compare</c>, returning envelope data (design C).</summary>
    Task<AgentWorkbenchResult<AgentAnalyzeResult>> CompareAnalyzeAsync(Guid runId, CancellationToken cancellationToken = default);

    /// <summary>Compares stored versions using <c>agent observe diff|compare --against</c> for one Observation (design C).</summary>
    /// <remarks>
    /// In Tune and Trim, pass the current revision as revisionId and the selected historical revision
    /// as againstRevisionId. If current changes before the operation, it may return StaleRevision.
    /// </remarks>
    Task<AgentWorkbenchResult<AgentObservationResult>> CompareRevisionsAsync(Guid runId, Guid revisionId, Guid againstRevisionId,
        AgentWorkbenchOperationContext context, CancellationToken cancellationToken = default);

    /// <summary>Finishes a Tune or Trim run using free <c>agent finish</c>, even after exhaustion (design C).</summary>
    /// <remarks>Return envelope <c>data.outcome</c>. The selected revision may differ from the current revision.</remarks>
    Task<AgentWorkbenchResult<AgentRunOutcome>> FinishAsync(Guid runId,
        AgentWorkbenchOperationContext context, CancellationToken cancellationToken = default);
}
