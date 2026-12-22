namespace DeckFlow.Core.Agent;

/// <summary>Allowlisted data for an approved provider.</summary>
/// <param name="Provider">Approved provider.</param>
/// <param name="AllowedData">Approved data kinds.</param>
public sealed record AgentContextProviderPermission(
    AgentProvider Provider,
    IReadOnlyList<AgentProviderData> AllowedData);
