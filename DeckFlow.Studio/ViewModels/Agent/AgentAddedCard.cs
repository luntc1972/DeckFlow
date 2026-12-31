namespace DeckFlow.Studio.ViewModels.Agent;

/// <summary>A card the owner makes available for the agent to add to the deck.</summary>
/// <param name="CardId">The canonical card ID.</param>
/// <param name="Name">The canonical card name.</param>
public sealed record AgentAddedCard(Guid CardId, string Name);
