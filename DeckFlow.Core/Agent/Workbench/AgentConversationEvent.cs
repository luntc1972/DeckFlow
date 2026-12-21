namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Represents a replayable event within a session.</summary>
public sealed record AgentConversationEvent
{
    /// <summary>Gets the session event sequence.</summary>
    public long Sequence { get; init; }

    /// <summary>Gets the job that emitted the event.</summary>
    public required Guid JobId { get; init; }

    /// <summary>Gets the event kind.</summary>
    public AgentConversationEventKind Kind { get; init; }

    /// <summary>Gets the event content as untrusted text.</summary>
    public required string Text { get; init; }

    /// <summary>Gets the event timestamp.</summary>
    public DateTimeOffset Timestamp { get; init; }
}
