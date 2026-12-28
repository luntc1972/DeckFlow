namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Reads changes to an agent run in sequence order.</summary>
public interface IAgentRunFeed
{
    /// <summary>Reads events after the cursor, or returns only the latest position when the cursor is null.</summary>
    /// <remarks>A cursor from another epoch or beyond the latest sequence requires a resync.</remarks>
    AgentRunFeedPage Read(Guid runId, AgentRunFeedCursor? after);
}
