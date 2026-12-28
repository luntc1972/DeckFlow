using DeckFlow.Core.Agent;
using DeckFlow.Core.Goldfish.Swaps;

namespace DeckFlow.CLI.Agent;

internal sealed record ObservedSwapInteractionCard(
    AgentUntrustedText Name, int Copies, InteractionJob[] Jobs, InteractionTarget[] Hits, bool FromOwner);
