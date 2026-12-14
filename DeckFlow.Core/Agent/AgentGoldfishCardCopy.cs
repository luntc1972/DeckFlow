namespace DeckFlow.Core.Agent;

/// <summary>Identifies a copy of a canonical card in the deck.</summary>
/// <param name="CardId">The card's canonical ID.</param>
/// <param name="CopyIndex">The zero-based index among copies with that ID.</param>
public sealed record AgentGoldfishCardCopy(Guid CardId, int CopyIndex);
