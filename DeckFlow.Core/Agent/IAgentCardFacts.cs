namespace DeckFlow.Core.Agent;

/// <summary>Read-only access to bounded facts for session-resolved canonical Scryfall IDs.</summary>
public interface IAgentCardFacts
{
    /// <summary>Resolves up to one Scryfall collection batch. Null indicates the collection was unavailable.</summary>
    Task<IReadOnlyList<AgentCardFacts>?> ResolveAsync(
        IReadOnlyList<Guid> canonicalIds, CancellationToken cancellationToken = default);

    /// <summary>Reads rulings for one verified canonical ID. Null indicates unavailable rulings.</summary>
    Task<AgentCardRulings?> GetRulingsAsync(Guid canonicalId, CancellationToken cancellationToken = default);
}
