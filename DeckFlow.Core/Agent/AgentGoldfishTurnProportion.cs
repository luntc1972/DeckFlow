namespace DeckFlow.Core.Agent;

/// <summary>The cumulative observed share of castable trials by a turn.</summary>
public sealed record AgentGoldfishTurnProportion(int Turn, double Proportion, AgentGoldfishInterval Interval);
