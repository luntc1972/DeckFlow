using DeckFlow.Core.Agent;

namespace DeckFlow.Studio.Models.Agent;

/// <summary>A comparison of two deck revisions.</summary>
public sealed record AgentRevisionComparison
{
    /// <summary>The first revision identifier.</summary>
    public string First { get; init; } = "";

    /// <summary>The second revision identifier.</summary>
    public string Second { get; init; } = "";

    /// <summary>The engine ordering relationship, when available.</summary>
    public AgentAnalyzeRankingRelation? Relation { get; init; }

    /// <summary>Whether both decklists are available to establish card changes.</summary>
    public bool HasCardChanges { get; init; } = true;

    /// <summary>The additions from first to second.</summary>
    public IReadOnlyList<AgentCardChange> Adds { get; init; } = [];

    /// <summary>The removals from first to second.</summary>
    public IReadOnlyList<AgentCardChange> Removes { get; init; } = [];

    /// <summary>Measured goal differences.</summary>
    public IReadOnlyList<AgentEvaluationRow> Goals { get; init; } = [];

    /// <summary>Reported legality evidence.</summary>
    public IReadOnlyList<string> Legality { get; init; } = [];

    /// <summary>Reported required-package evidence.</summary>
    public IReadOnlyList<string> RequiredPackages { get; init; } = [];

    /// <summary>Reported bracket evidence.</summary>
    public IReadOnlyList<string> BracketEvidence { get; init; } = [];

    /// <summary>Reported qualitative trade-offs.</summary>
    public IReadOnlyList<string> TradeOffs { get; init; } = [];
}
