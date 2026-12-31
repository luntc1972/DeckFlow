using DeckFlow.Core.Agent;

namespace DeckFlow.CLI.Agent;

internal sealed record ObservedSwapCoverage(
    int NonlandCopies, int FullCopies, int? ApproximateCopies,
    IReadOnlyList<ObservedSwapApproximateUnreadCard>? ApproximateUnreadLines, ObservedSwapApproximation? Approximation,
    int AiReadLineCopies, double Share, IReadOnlyList<ObservedSwapCoverageCard> PartialCards,
    IReadOnlyList<ObservedSwapCoverageCard> NoneCards, IReadOnlyList<AgentUntrustedText> IncompleteCommanders);
