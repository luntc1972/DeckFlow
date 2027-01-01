using DeckFlow.Core.Agent;
using DeckFlow.Core.Goldfish;

namespace DeckFlow.CLI.Agent;

internal sealed record ObservedSwapCoverageCard(
    AgentUntrustedText Name, GoldfishCardStatus Status, IReadOnlyList<ObservedSwapOracleLine> Lines);
