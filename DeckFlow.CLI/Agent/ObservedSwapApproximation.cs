using DeckFlow.Core.Goldfish;

namespace DeckFlow.CLI.Agent;

internal sealed record ObservedSwapApproximation(
    GoldfishCoverage.ReadingCount Exact, GoldfishCoverage.ReadingCount Approximate,
    GoldfishCoverage.ReadingCount PartlyRead, GoldfishCoverage.ReadingCount NotRead, int CheckedCopies,
    int UncheckedCopies, IReadOnlyList<ObservedSwapApproximateCard> Cards, bool RespondsToOpponentCasts);
