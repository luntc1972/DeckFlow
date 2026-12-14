namespace DeckFlow.Core.Agent;

/// <summary>An observed share of trials and its descriptive interval.</summary>
public sealed record AgentGoldfishProportion(double Proportion, AgentGoldfishInterval Interval);
