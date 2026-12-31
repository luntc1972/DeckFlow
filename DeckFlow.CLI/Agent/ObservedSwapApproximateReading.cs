using DeckFlow.Core.Agent;

namespace DeckFlow.CLI.Agent;

internal sealed record ObservedSwapApproximateReading(
    AgentUntrustedText Reason, bool Checked);
