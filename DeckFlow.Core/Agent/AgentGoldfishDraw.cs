namespace DeckFlow.Core.Agent;

/// <summary>A fixed number of cards drawn.</summary>
/// <param name="Count">The number of cards to draw.</param>
public sealed record AgentGoldfishDraw(int Count) : AgentGoldfishEffect(AgentGoldfishEffectSource.CardFacts);
