namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Classifies conversation events.</summary>
public enum AgentConversationEventKind
{
    /// <summary>Conversation text.</summary>
    Message,

    /// <summary>A tool call summary.</summary>
    ToolSummary,

    /// <summary>A job status update.</summary>
    Status,

    /// <summary>A job error.</summary>
    Error,

    /// <summary>The job completed.</summary>
    Completed,

    /// <summary>The job was cancelled.</summary>
    Cancelled
}
