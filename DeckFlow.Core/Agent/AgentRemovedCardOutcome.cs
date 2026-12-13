namespace DeckFlow.Core.Agent;

/// <summary>A removed card quantity and its known combo impact at the applied revision.</summary>
public sealed record AgentRemovedCardOutcome
{
    /// <summary>Gets the removed card's canonical ID, zone and quantity.</summary>
    public required AgentCardQuantity Card { get; init; }

    /// <summary>Gets affected paths, verified alternatives, shared bottleneck and evidence coverage.</summary>
    public required AgentComboRemovalImpact ComboImpact { get; init; }
}
