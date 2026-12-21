namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Identifies an open conversation.</summary>
public sealed record AgentConversationSession
{
    /// <summary>Gets the conversation session ID.</summary>
    public required Guid SessionId { get; init; }
}
