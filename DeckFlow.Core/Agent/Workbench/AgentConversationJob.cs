namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Identifies the job accepted for a conversation message.</summary>
public sealed record AgentConversationJob
{
    /// <summary>Gets the conversation job ID.</summary>
    public required Guid JobId { get; init; }
}
