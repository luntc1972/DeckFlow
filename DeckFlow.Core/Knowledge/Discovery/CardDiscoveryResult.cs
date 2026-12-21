namespace DeckFlow.Core.Knowledge.Discovery;

/// <summary>Ranked candidates and search diagnostics for the supplied commander context.</summary>
public sealed record CardDiscoveryResult(
    IReadOnlyList<string> CommanderNames,
    IReadOnlyList<string> ColorIdentity,
    string RoleKey,
    string ScryfallQuery,
    IReadOnlyList<DiscoveryCandidate> Candidates,
    int ScannedCount,
    IReadOnlyDictionary<string, int> ExcludedCounts,
    bool SearchTruncated,
    IReadOnlyList<string> Warnings);
