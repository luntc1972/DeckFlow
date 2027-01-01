using DeckFlow.Core.Agent;

namespace DeckFlow.CLI.Agent;

internal sealed record ObservedSwapAddedSkippedCombo(
    int Number, IReadOnlyList<AgentUntrustedText> CardNames, AgentUntrustedText Reason);
