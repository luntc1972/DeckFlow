using DeckFlow.CLI.AgentTools.Dto;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Goldfish.Swaps;

namespace DeckFlow.CLI.Agent;

internal sealed record ObservedSwapVariant(
    int Number, IReadOnlyList<ObservedSwapPair> Swaps, SwapVerdict Verdict, string VerdictLabel,
    IReadOnlyList<AgentUntrustedText> Reasons, IReadOnlyList<AgentUntrustedText> GivesUp,
    IReadOnlyList<AgentUntrustedText> Notes, IReadOnlyList<AgentUntrustedText> FitsYourPlan,
    SwapTestPointsData ScreenedDifference, ObservedSwapMeasurement? Measurement, ObservedSwapComboOdds? ComboOdds,
    ObservedSwapInteraction InteractionAfter, IReadOnlyList<ObservedSwapInteractionCard> CountedCardsAdded,
    IReadOnlyList<ObservedSwapInteractionCard> CountedCardsRemoved);
