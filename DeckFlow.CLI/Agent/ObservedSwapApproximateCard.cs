using DeckFlow.Core.Agent;

namespace DeckFlow.CLI.Agent;

internal sealed record ObservedSwapApproximateCard(
    AgentUntrustedText Name, bool Checked, IReadOnlyList<ObservedSwapApproximateReading> Readings);
