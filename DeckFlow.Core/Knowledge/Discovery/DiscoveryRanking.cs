namespace DeckFlow.Core.Knowledge.Discovery;

/// <summary>Orders discovery candidates by evidence strength and deterministic tie breakers.</summary>
internal static class DiscoveryRanking
{
    internal static IOrderedEnumerable<DiscoveryCandidate> Rank(IEnumerable<DiscoveryCandidate> candidates)
        => candidates
            .OrderByDescending(candidate => candidate.CommanderObservationCount)
            .ThenByDescending(candidate => candidate.MaxCategoryDeckCount)
            .ThenByDescending(candidate => candidate.Evidence.Count)
            .ThenBy(candidate => candidate.ManaValue)
            .ThenBy(candidate => candidate.Name, StringComparer.Ordinal)
            .ThenBy(candidate => candidate.ScryfallId, StringComparer.Ordinal);
}
