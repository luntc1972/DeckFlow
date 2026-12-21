namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Provides conversation jobs and replayable events (design C). There is no dedicated CLI verb.</summary>
/// <remarks>Adapters reject empty session, run, job, and operation identifiers.</remarks>
public interface IAgentConversationService
{
    /// <summary>Starts a conversation session for the run.</summary>
    Task<AgentWorkbenchResult<AgentConversationSession>> StartSessionAsync(Guid runId,
        AgentWorkbenchOperationContext context, CancellationToken cancellationToken = default);

    /// <summary>Returns a job ID before any model or CLI call. Treat text as untrusted.</summary>
    Task<AgentWorkbenchResult<AgentConversationJob>> SendMessageAsync(Guid sessionId, string text,
        AgentWorkbenchOperationContext context, CancellationToken cancellationToken = default);

    /// <summary>Streams events with sequence greater than afterSequence.</summary>
    /// <remarks>Reconnect with the last seen Sequence. A reload must not start a second job.</remarks>
    IAsyncEnumerable<AgentConversationEvent> StreamEventsAsync(Guid sessionId, long afterSequence,
        CancellationToken cancellationToken = default);

    /// <summary>Requests cancellation of an existing job.</summary>
    Task<AgentWorkbenchResult> CancelAsync(Guid jobId, CancellationToken cancellationToken = default);
}
