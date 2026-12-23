namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Reports the outcome of initializing a run.</summary>
/// <param name="Kind">Whether creation was confirmed, ruled out, or remains unknown.</param>
/// <param name="RunId">The new run ID when creation was confirmed.</param>
/// <param name="Outcome">The workbench operation outcome.</param>
/// <param name="Message">The message shown to the owner.</param>
/// <param name="OperationId">The correlation ID for this initialization.</param>
/// <param name="ErrorReplyReceived">Whether the CLI supplied a complete init error reply.</param>
public sealed record AgentRunInitializationResult(
    AgentRunInitializationKind Kind,
    Guid? RunId,
    AgentWorkbenchOutcome Outcome,
    string Message,
    Guid OperationId,
    bool ErrorReplyReceived);
