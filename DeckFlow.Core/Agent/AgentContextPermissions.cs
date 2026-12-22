namespace DeckFlow.Core.Agent;

/// <summary>Allowlisted knowledge and provider permissions.</summary>
/// <param name="KnowledgeSource">Sealed knowledge source.</param>
/// <param name="Providers">Approved provider and data pairs.</param>
public sealed record AgentContextPermissions(
    AgentProvider KnowledgeSource,
    IReadOnlyList<AgentContextProviderPermission> Providers);
