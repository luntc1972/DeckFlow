using DeckFlow.Core.Agent;
using DeckFlow.Core.Goldfish;

namespace DeckFlow.CLI.Agent;

internal sealed record ObservedSwapOracleLine(
    AgentUntrustedText Text, GoldfishLineStatus Status, AgentUntrustedText? ApproximationReason);
