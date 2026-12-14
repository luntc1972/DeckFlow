namespace DeckFlow.Core.Agent;

/// <summary>The effects and coverage found for a canonical card.</summary>
/// <param name="CardId">The card's canonical ID.</param>
/// <param name="Status">How much of the card the parser modeled.</param>
/// <param name="Effects">Recognized effects in Oracle order, with implicit land mana first.</param>
public sealed record AgentGoldfishParseResult(
    Guid CardId,
    AgentGoldfishModelingStatus Status,
    IReadOnlyList<AgentGoldfishEffect> Effects);
