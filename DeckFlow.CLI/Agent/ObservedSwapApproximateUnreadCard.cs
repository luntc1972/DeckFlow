using DeckFlow.Core.Agent;

namespace DeckFlow.CLI.Agent;

internal sealed record ObservedSwapApproximateUnreadCard(
    AgentUntrustedText Name, IReadOnlyList<ObservedSwapOracleLine> Lines);
