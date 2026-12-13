using DeckFlow.Core.Agent;

namespace DeckFlow.CLI.Agent;

/// <summary>One numeric statistic from the deck comparison.</summary>
/// <param name="Label">Untrusted label identifying the statistic.</param>
/// <param name="DeckAValue">Value for the current deck.</param>
/// <param name="DeckBValue">Value for the comparison deck.</param>
/// <param name="Delta">Comparison value minus current value.</param>
public sealed record ObservedCompareStatistic(AgentUntrustedText Label, decimal DeckAValue, decimal DeckBValue, decimal Delta);
