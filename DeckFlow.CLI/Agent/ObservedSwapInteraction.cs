using DeckFlow.Core.Agent;
using DeckFlow.Core.Goldfish.Swaps;

namespace DeckFlow.CLI.Agent;

internal sealed record ObservedSwapInteraction(
    IReadOnlyDictionary<InteractionJob, int> Counts, IReadOnlyDictionary<string, ObservedSwapFloor> Floors,
    IReadOnlyList<ObservedSwapInteractionCard> Cards, IReadOnlyList<AgentUntrustedText> UnclearCards);
