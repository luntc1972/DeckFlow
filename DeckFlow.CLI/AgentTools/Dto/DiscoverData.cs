namespace DeckFlow.CLI.AgentTools.Dto;

/// <summary>Ranked card candidates and search diagnostics; warnings are reported in the envelope.</summary>
public sealed record DiscoverData(
    IReadOnlyList<string> CommanderNames,
    IReadOnlyList<string> ColorIdentity,
    string RoleKey,
    string ScryfallQuery,
    IReadOnlyList<DiscoveryCandidateData> Candidates,
    int ScannedCount,
    IReadOnlyDictionary<string, int> ExcludedCounts,
    bool SearchTruncated);
