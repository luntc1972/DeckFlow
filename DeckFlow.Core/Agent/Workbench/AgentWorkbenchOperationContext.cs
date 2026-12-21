namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Carries caller identity and operation correlation.</summary>
public sealed record AgentWorkbenchOperationContext
{
    /// <summary>OperationId is a correlation id and a UI/adapter in-flight de-duplication key.
    /// The run store does not know it; preview replay is content-based (same change-set hash).
    /// An adapter that offers idempotency must persist OperationId -&gt; recorded result and must not re-invoke the command for a known id.
    /// After a failed or lost call, reconcile through GetStatusAsync before retrying; a retry may charge according to the CLI and store rules regardless of OperationId.</summary>
    public required Guid OperationId { get; init; }

    /// <summary>Identifies the caller.</summary>
    public required AgentWorkbenchCaller Caller { get; init; }

    /// <summary>Checks the required correlation ID.</summary>
    public string? Validate() => OperationId == Guid.Empty ? "Operation ID must be nonempty." : null;
}
