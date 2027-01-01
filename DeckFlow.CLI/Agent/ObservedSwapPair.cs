using DeckFlow.Core.Agent;

namespace DeckFlow.CLI.Agent;

internal sealed record ObservedSwapPair(
    AgentUntrustedText Out, AgentUntrustedText In);
