using DeckFlow.Core.Agent;
using DeckFlow.Core.Goldfish;

namespace DeckFlow.CLI.Agent;

internal sealed record ObservedSwapCombo(
    IReadOnlyList<AgentUntrustedText> CardNames, GoldfishComboResult Results);
