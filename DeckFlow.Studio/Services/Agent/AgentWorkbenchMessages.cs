namespace DeckFlow.Studio.Services.Agent;

/// <summary>Provides shared messages for Agent Workbench services.</summary>
internal static class AgentWorkbenchMessages
{
    /// <summary>The message shown when an action is not connected to the agent.</summary>
    public const string NotConnected = "This action is not connected to the agent.";

    /// <summary>The message shown for run actions that Studio does not support yet.</summary>
    public const string NotAvailableYet = "Starting runs and changing runs from Studio is not available yet.";

    /// <summary>The message shown when the configured run folder cannot be read.</summary>
    public const string RunFolderUnreadable = "Studio could not read the run folder. Check the Agent Workbench setup.";
}
