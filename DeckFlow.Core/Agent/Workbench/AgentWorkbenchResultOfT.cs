namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Represents a Workbench result carrying a value on success.</summary>
public sealed record AgentWorkbenchResult<T>
{
    /// <summary>Gets the outcome classification.</summary>
    public AgentWorkbenchOutcome Outcome { get; init; }

    /// <summary>Gets the recognized Core error code, if any.</summary>
    public AgentErrorCode? ErrorCode { get; init; }

    /// <summary>Gets user-safe, untrusted text. Never include paths or secrets.</summary>
    public required string Message { get; init; }

    /// <summary>Gets the operation correlation ID.</summary>
    public Guid OperationId { get; init; }

    /// <summary>Gets post-call envelope status, including failures when a run was opened.</summary>
    public AgentRunStatusSummary? Status { get; init; }

    /// <summary>Gets the CLI envelope schema version (currently 1). Adapters reject unknown versions.</summary>
    public int? SchemaVersion { get; init; }

    /// <summary>Gets the value on success.</summary>
    public T? Value { get; init; }

    /// <summary>Creates a result with outcome <see cref="AgentWorkbenchOutcome.Succeeded"/>.</summary>
    public static AgentWorkbenchResult<T> Succeeded(Guid operationId, T value, string message, AgentRunStatusSummary? status = null, int? schemaVersion = null) => new()
    {
        Outcome = AgentWorkbenchOutcome.Succeeded,
        Value = value,
        Message = message,
        OperationId = operationId,
        Status = status,
        SchemaVersion = schemaVersion
    };

    /// <summary>Creates a result with outcome <see cref="AgentWorkbenchOutcome.MalformedInput"/>.</summary>
    public static AgentWorkbenchResult<T> MalformedInput(Guid operationId, string message, AgentRunStatusSummary? status = null, int? schemaVersion = null) => new()
    {
        Outcome = AgentWorkbenchOutcome.MalformedInput,
        Message = message,
        OperationId = operationId,
        Status = status,
        SchemaVersion = schemaVersion
    };

    /// <summary>Creates a result with outcome <see cref="AgentWorkbenchOutcome.Rejected"/>.</summary>
    public static AgentWorkbenchResult<T> Rejected(Guid operationId, string message, AgentErrorCode? errorCode, AgentRunStatusSummary? status = null, int? schemaVersion = null) => new()
    {
        Outcome = AgentWorkbenchOutcome.Rejected,
        ErrorCode = errorCode,
        Message = message,
        OperationId = operationId,
        Status = status,
        SchemaVersion = schemaVersion
    };

    /// <summary>Creates a result with outcome <see cref="AgentWorkbenchOutcome.Exhausted"/>.</summary>
    public static AgentWorkbenchResult<T> Exhausted(Guid operationId, string message, AgentErrorCode errorCode, AgentRunStatusSummary? status = null, int? schemaVersion = null) => new()
    {
        Outcome = AgentWorkbenchOutcome.Exhausted,
        ErrorCode = errorCode,
        Message = message,
        OperationId = operationId,
        Status = status,
        SchemaVersion = schemaVersion
    };

    /// <summary>Creates a result with outcome <see cref="AgentWorkbenchOutcome.ExecutionFailure"/>.</summary>
    public static AgentWorkbenchResult<T> ExecutionFailure(Guid operationId, string message, AgentRunStatusSummary? status = null, int? schemaVersion = null) => new()
    {
        Outcome = AgentWorkbenchOutcome.ExecutionFailure,
        Message = message,
        OperationId = operationId,
        Status = status,
        SchemaVersion = schemaVersion
    };

    /// <summary>Creates a result with outcome <see cref="AgentWorkbenchOutcome.Stale"/>.</summary>
    public static AgentWorkbenchResult<T> Stale(Guid operationId, string message, AgentRunStatusSummary? status = null, int? schemaVersion = null) => new()
    {
        Outcome = AgentWorkbenchOutcome.Stale,
        ErrorCode = AgentErrorCode.StaleRevision,
        Message = message,
        OperationId = operationId,
        Status = status,
        SchemaVersion = schemaVersion
    };

    /// <summary>Creates a result with outcome <see cref="AgentWorkbenchOutcome.Cancelled"/>.</summary>
    public static AgentWorkbenchResult<T> Cancelled(Guid operationId, string message, AgentRunStatusSummary? status = null, int? schemaVersion = null) => new()
    {
        Outcome = AgentWorkbenchOutcome.Cancelled,
        ErrorCode = AgentErrorCode.ObservationCancelled,
        Message = message,
        OperationId = operationId,
        Status = status,
        SchemaVersion = schemaVersion
    };

    /// <summary>Creates a result with outcome <see cref="AgentWorkbenchOutcome.TimedOut"/>.</summary>
    public static AgentWorkbenchResult<T> TimedOut(Guid operationId, string message, AgentRunStatusSummary? status = null, int? schemaVersion = null) => new()
    {
        Outcome = AgentWorkbenchOutcome.TimedOut,
        ErrorCode = AgentErrorCode.ObservationTimedOut,
        Message = message,
        OperationId = operationId,
        Status = status,
        SchemaVersion = schemaVersion
    };

    /// <summary>Creates a result with outcome <see cref="AgentWorkbenchOutcome.NotConnected"/>.</summary>
    public static AgentWorkbenchResult<T> NotConnected(Guid operationId, string message, AgentRunStatusSummary? status = null, int? schemaVersion = null) => new()
    {
        Outcome = AgentWorkbenchOutcome.NotConnected,
        Message = message,
        OperationId = operationId,
        Status = status,
        SchemaVersion = schemaVersion
    };
}
