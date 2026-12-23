using DeckFlow.CLI.CategoryKnowledgeApi;

namespace DeckFlow.CLI.AgentTools;

/// <summary>Configures the services and data paths for an agent tool invocation.</summary>
/// <param name="KnowledgeSource">The explicitly selected category knowledge source.</param>
/// <param name="DataDir">The resolved directory for local data files.</param>
/// <param name="ContentRoot">The content root containing shipped baseline data.</param>
/// <param name="Api">Authenticated API options required for production knowledge.</param>
public sealed record AgentToolHostOptions(
    AgentKnowledgeSource KnowledgeSource,
    string DataDir,
    string ContentRoot,
    CategoryKnowledgeApiClientOptions? Api)
{
    /// <summary>Gets whether the tool requires the local category knowledge file.</summary>
    public bool NeedsLocalKnowledge { get; init; } = true;
}
