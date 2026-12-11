namespace DeckFlow.Core.Agent;

/// <summary>
/// Budget and provenance supplied by the trusted user-file adapter.
/// </summary>
public sealed record AgentUserBudgetFile
{
    /// <summary>Parsed user-authored limits.</summary>
    public AgentBudget Limits { get; init; } = new();

    /// <summary>Fingerprint of the user budget file content.</summary>
    public string ContentHash { get; init; } = string.Empty;
}
