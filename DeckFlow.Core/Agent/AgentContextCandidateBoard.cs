namespace DeckFlow.Core.Agent;

/// <summary>A sealed candidate board with named card references.</summary>
/// <param name="Kind">Sealed board kind.</param>
/// <param name="Cards">Board cards in sealed order.</param>
public sealed record AgentContextCandidateBoard(
    AgentCandidateBoardKind Kind,
    IReadOnlyList<AgentContextCard> Cards);
