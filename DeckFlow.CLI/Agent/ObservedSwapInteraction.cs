using DeckFlow.CLI.AgentTools.Dto;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Goldfish.Swaps;

namespace DeckFlow.CLI.Agent;

internal sealed record ObservedSwapInteraction(
    IReadOnlyDictionary<InteractionJob, int> Counts, IReadOnlyDictionary<string, SwapTestFloorData> Floors,
    IReadOnlyList<ObservedSwapInteractionCard> Cards, IReadOnlyList<AgentUntrustedText> UnclearCards);
