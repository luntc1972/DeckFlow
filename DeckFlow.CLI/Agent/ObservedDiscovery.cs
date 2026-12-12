namespace DeckFlow.CLI.Agent;

/// <summary>Discovery facts admitted to the session.</summary>
/// <param name="CommanderNames">Names used to scope discovery.</param>
/// <param name="ColorIdentity">Color identity applied to discovery.</param>
/// <param name="RoleKey">Role used for discovery.</param>
/// <param name="Candidates">Sanitized candidates.</param>
/// <param name="ScannedCount">Number of scanned entries.</param>
/// <param name="ExcludedCounts">Counts grouped by exclusion reason.</param>
/// <param name="SearchTruncated">Whether the provider search was truncated.</param>
public sealed record ObservedDiscovery(
    IReadOnlyList<string> CommanderNames,
    IReadOnlyList<string> ColorIdentity,
    string RoleKey,
    IReadOnlyList<ObservedDiscoveryCandidate> Candidates,
    int ScannedCount,
    IReadOnlyDictionary<string, int> ExcludedCounts,
    bool SearchTruncated);
