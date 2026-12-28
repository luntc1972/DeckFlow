using DeckFlow.Core.Agent;

namespace DeckFlow.CLI.Agent;

internal sealed record ObservedSwapSkippedCombo(
    IReadOnlyList<AgentUntrustedText> CardNames, AgentUntrustedText Reason, bool NoSupportedPayoff);
