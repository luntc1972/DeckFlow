namespace DeckFlow.CLI.AgentTools;

/// <summary>Selects the category knowledge source for an agent tool invocation.</summary>
public enum AgentKnowledgeSource
{
    /// <summary>Use the authenticated production category knowledge API.</summary>
    Prod,

    /// <summary>Use the category knowledge database in the local data directory.</summary>
    Local
}
