namespace DeckFlow.Studio.Models.Agent;

/// <summary>Kinds of visible conversation entries.</summary>
public enum AgentConversationKind
{
    /// <summary>A conversation message.</summary>
    Message,

    /// <summary>A summary of a tool result.</summary>
    ToolSummary,

    /// <summary>An activity status update.</summary>
    Status,

    /// <summary>A concise rationale intended for the owner.</summary>
    StrategicRationale
}
