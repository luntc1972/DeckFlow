namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Represents a Workbench result without a value.</summary>
public sealed record AgentWorkbenchResult
{
    /// <summary>Gets the outcome classification.</summary>
    public AgentWorkbenchOutcome Outcome { get; init; }

    /// <summary>Gets the recognized Core error code, if any.</summary>
    public AgentErrorCode? ErrorCode { get; init; }

    /// <summary>Gets user-safe, untrusted text. Never include paths or secrets.</summary>
    public required string Message { get; init; }

    /// <summary>Gets the operation correlation ID.</summary>
    public Guid OperationId { get; init; }

    /// <summary>Gets the revision IDs when a proposal decision found a stale revision.</summary>
    public AgentStaleRevisions? StaleRevisions { get; init; }

    /// <summary>Gets post-call envelope status, including failures when a run was opened.</summary>
    public AgentRunStatusSummary? Status { get; init; }

    /// <summary>Gets the CLI envelope schema version (currently 1). Adapters reject unknown versions.</summary>
    public int? SchemaVersion { get; init; }

    /// <summary>Creates a result with outcome <see cref="AgentWorkbenchOutcome.Succeeded"/>.</summary>
    public static AgentWorkbenchResult Succeeded(Guid operationId, string message, AgentRunStatusSummary? status = null, int? schemaVersion = null) => new()
    {
        Outcome = AgentWorkbenchOutcome.Succeeded,
        Message = message,
        OperationId = operationId,
        Status = status,
        SchemaVersion = schemaVersion
    };

    /// <summary>Creates a result with outcome <see cref="AgentWorkbenchOutcome.MalformedInput"/>.</summary>
    public static AgentWorkbenchResult MalformedInput(Guid operationId, string message, AgentRunStatusSummary? status = null, int? schemaVersion = null) => new()
    {
        Outcome = AgentWorkbenchOutcome.MalformedInput,
        Message = message,
        OperationId = operationId,
        Status = status,
        SchemaVersion = schemaVersion
    };

    /// <summary>Creates a result with outcome <see cref="AgentWorkbenchOutcome.Rejected"/>.</summary>
    public static AgentWorkbenchResult Rejected(Guid operationId, string message, AgentErrorCode? errorCode, AgentRunStatusSummary? status = null, int? schemaVersion = null) => new()
    {
        Outcome = AgentWorkbenchOutcome.Rejected,
        ErrorCode = errorCode,
        Message = message,
        OperationId = operationId,
        Status = status,
        SchemaVersion = schemaVersion
    };

    /// <summary>Creates a result with outcome <see cref="AgentWorkbenchOutcome.Exhausted"/>.</summary>
    public static AgentWorkbenchResult Exhausted(Guid operationId, string message, AgentErrorCode errorCode, AgentRunStatusSummary? status = null, int? schemaVersion = null) => new()
    {
        Outcome = AgentWorkbenchOutcome.Exhausted,
        ErrorCode = errorCode,
        Message = message,
        OperationId = operationId,
        Status = status,
        SchemaVersion = schemaVersion
    };

    /// <summary>Creates a result with outcome <see cref="AgentWorkbenchOutcome.ExecutionFailure"/>.</summary>
    public static AgentWorkbenchResult ExecutionFailure(Guid operationId, string message, AgentRunStatusSummary? status = null, int? schemaVersion = null) => new()
    {
        Outcome = AgentWorkbenchOutcome.ExecutionFailure,
        Message = message,
        OperationId = operationId,
        Status = status,
        SchemaVersion = schemaVersion
    };

    /// <summary>Creates a result with outcome <see cref="AgentWorkbenchOutcome.Stale"/>.</summary>
    public static AgentWorkbenchResult Stale(Guid operationId, string message, AgentRunStatusSummary? status = null, int? schemaVersion = null) => new()
    {
        Outcome = AgentWorkbenchOutcome.Stale,
        ErrorCode = AgentErrorCode.StaleRevision,
        Message = message,
        OperationId = operationId,
        Status = status,
        SchemaVersion = schemaVersion
    };

    /// <summary>Creates a stale result with the current run revision and the proposal's base revision.</summary>
    public static AgentWorkbenchResult StaleRevision(Guid operationId, Guid currentRevisionId, Guid baseRevisionId) =>
        Stale(operationId, AgentStaleRevisions.Describe(currentRevisionId.ToString("D"), baseRevisionId.ToString("D")))
        with
        {
            StaleRevisions = new(currentRevisionId, baseRevisionId)
        };

    /// <summary>Creates a result with outcome <see cref="AgentWorkbenchOutcome.Cancelled"/>.</summary>
    public static AgentWorkbenchResult Cancelled(Guid operationId, string message, AgentRunStatusSummary? status = null, int? schemaVersion = null) => new()
    {
        Outcome = AgentWorkbenchOutcome.Cancelled,
        ErrorCode = AgentErrorCode.ObservationCancelled,
        Message = message,
        OperationId = operationId,
        Status = status,
        SchemaVersion = schemaVersion
    };

    /// <summary>Creates a result with outcome <see cref="AgentWorkbenchOutcome.TimedOut"/>.</summary>
    public static AgentWorkbenchResult TimedOut(Guid operationId, string message, AgentRunStatusSummary? status = null, int? schemaVersion = null) => new()
    {
        Outcome = AgentWorkbenchOutcome.TimedOut,
        ErrorCode = AgentErrorCode.ObservationTimedOut,
        Message = message,
        OperationId = operationId,
        Status = status,
        SchemaVersion = schemaVersion
    };

    /// <summary>Creates a result with outcome <see cref="AgentWorkbenchOutcome.NotConnected"/>.</summary>
    public static AgentWorkbenchResult NotConnected(Guid operationId, string message, AgentRunStatusSummary? status = null, int? schemaVersion = null) => new()
    {
        Outcome = AgentWorkbenchOutcome.NotConnected,
        Message = message,
        OperationId = operationId,
        Status = status,
        SchemaVersion = schemaVersion
    };
}
