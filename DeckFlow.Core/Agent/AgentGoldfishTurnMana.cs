namespace DeckFlow.Core.Agent;

/// <summary>Mean producible mana at the start of a turn's casting loop.</summary>
public sealed record AgentGoldfishTurnMana(int Turn, double Mean, AgentGoldfishInterval Interval);
