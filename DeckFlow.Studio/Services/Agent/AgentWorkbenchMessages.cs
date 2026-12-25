namespace DeckFlow.Studio.Services.Agent;

/// <summary>Provides shared messages for Agent Workbench services.</summary>
internal static class AgentWorkbenchMessages
{
    /// <summary>The message shown when an action is not connected to the agent.</summary>
    public const string NotConnected = "This action is not connected to the agent.";

    /// <summary>The visible reason for actions handled in the agent's own session.</summary>
    public const string AgentSessionOnly = "This action is not available in Studio yet. Use the agent's own session.";

    /// <summary>The message shown when the configured run folder cannot be read.</summary>
    public const string RunFolderUnreadable = "Studio could not read the run folder. Check the Agent Workbench setup.";
}
