namespace DeckFlow.Core.Agent;

/// <summary>The modeled effects available to one card copy in a goldfish simulation.</summary>
public sealed record AgentGoldfishCardEffects(
    AgentGoldfishCardCopy Card,
    IReadOnlyList<AgentGoldfishEffect> Effects);
