namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Provides draft, initialization, and read operations for a Workbench run (design B and C).</summary>
/// <remarks>Adapters reject empty run, revision, and operation identifiers at the boundary.</remarks>
public interface IAgentRunService
{
    /// <summary>Runs owner-only <c>tool draft-run-spec --deck &lt;source&gt; --output &lt;path&gt;</c> (design C).</summary>
    /// <remarks>
    /// The adapter owns the output path and reads the full spec after success. For inline text use
    /// <c>--deck -</c> and stdin. Unresolved initial-deck cards produce a user-safe failure message.
    /// </remarks>
    Task<AgentWorkbenchResult<AgentRunSpecDraft>> DraftRunSpecAsync(AgentDraftRunSpecRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Runs owner-only <c>agent init</c> using the reviewed spec and budget limits (design C).</summary>
    /// <remarks>
    /// The adapter writes both input files for <c>agent init &lt;runSpecPath&gt; &lt;budgetPath&gt;</c>.
    /// The result includes the new run ID when the CLI confirms creation.
    /// </remarks>
    Task<AgentRunInitializationResult> InitializeAsync(AgentInitializeRunRequest request,
        AgentWorkbenchOperationContext context, CancellationToken cancellationToken = default);

    /// <summary>Reads the current run through free <c>agent status</c> (design B and C).</summary>
    Task<AgentWorkbenchResult<AgentRunStatus>> GetStatusAsync(Guid runId, CancellationToken cancellationToken = default);

    /// <summary>Lists stored runs by mode and state (design C). The CLI has no listing verb.</summary>
    /// <remarks>Enumerate through validated run-root logic and avoid shell globs.</remarks>
    Task<AgentWorkbenchResult<IReadOnlyList<AgentRunSummary>>> ListRunsAsync(AgentRunListFilter filter,
        CancellationToken cancellationToken = default);

    /// <summary>Reads lineage from stored run state (design C). No single CLI verb provides it.</summary>
    Task<AgentWorkbenchResult<IReadOnlyList<AgentRunRevisionLineageEntry>>> GetRevisionHistoryAsync(Guid runId,
        CancellationToken cancellationToken = default);

    /// <summary>Reads a revision snapshot and stored evaluation (design C). No single CLI verb provides them.</summary>
    Task<AgentWorkbenchResult<AgentRunRevisionDetail>> GetRevisionAsync(Guid runId, Guid revisionId,
        CancellationToken cancellationToken = default);

    /// <summary>Reads the stored outcome for a finalized run.</summary>
    Task<AgentWorkbenchResult<AgentRunOutcome>> GetOutcomeAsync(Guid runId, CancellationToken cancellationToken = default);
}
