namespace DeckFlow.Core.Agent;

/// <summary>A revision card with pinned facts, parsed effects, and cast intent.</summary>
public sealed record AgentGoldfishDeckCard(
    Guid CardId,
    int Quantity,
    AgentCardFacts? Facts,
    AgentGoldfishParseResult ParseResult,
    bool NeverCast);
