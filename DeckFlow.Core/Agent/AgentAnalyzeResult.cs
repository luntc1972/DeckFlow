namespace DeckFlow.Core.Agent;

/// <summary>Stored evidence analysis of every indexed version in an analyze run.</summary>
public sealed record AgentAnalyzeResult
{
    /// <summary>Bottleneck hypotheses for the initial version and regressions from it.</summary>
    public required IReadOnlyList<AgentAnalyzeFinding> Diagnosis { get; init; }

    /// <summary>Eligible versions grouped by their evidence-supported positions.</summary>
    public required IReadOnlyList<AgentAnalyzeRankingGroup> Ranking { get; init; }

    /// <summary>Versions excluded by failed or unknown validation gates.</summary>
    public required IReadOnlyList<AgentAnalyzeFailure> FailingVersions { get; init; }

    /// <summary>Stored goldfish observations for eligible versions.</summary>
    public required IReadOnlyList<AgentAnalyzeGoldfishContext> GoldfishContext { get; init; }

    /// <summary>Reason goldfish is unavailable when its settings were not validly sealed.</summary>
    public string? GoldfishUnavailable { get; init; }

    /// <summary>Supported regressions relative to the initial version.</summary>
    public required IReadOnlyList<AgentAnalyzeFinding> TradeOffs { get; init; }

    /// <summary>Unresolved goals, gates, or comparisons.</summary>
    public required IReadOnlyList<AgentAnalyzeFinding> Unknowns { get; init; }

    /// <summary>Earlier goal measurements retained after a later omission.</summary>
    public IReadOnlyList<AgentAnalyzeFinding> Notices { get; init; } = [];

    /// <summary>Origin and parent of each version.</summary>
    public required IReadOnlyList<AgentAnalyzeLineage> Lineage { get; init; }

    /// <summary>Canonical card names, zones, and quantities by version.</summary>
    public required IReadOnlyDictionary<Guid, IReadOnlyList<AgentAnalyzeCard>> ExactList { get; init; }
}
