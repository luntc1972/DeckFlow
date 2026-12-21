namespace DeckFlow.Core.Integration.CategoryKnowledgeApi;

/// <summary>
/// Authentication protocol names for the keyed category knowledge API, shared by the server gate
/// and the CLI client. Kept apart from <see cref="CategoryKnowledgeApiRoutes"/> so that type holds
/// only route literals.
/// </summary>
public static class CategoryKnowledgeApiProtocol
{
    /// <summary>Request header that carries the owner agent key; the filter and the CLI client share it.</summary>
    public const string AgentKeyHeaderName = "X-DeckFlow-Agent-Key";

    /// <summary>Configuration key (environment variable) holding the owner agent key.</summary>
    public const string AgentKeyEnvVarName = "DECKFLOW_AGENT_API_KEY";
}
