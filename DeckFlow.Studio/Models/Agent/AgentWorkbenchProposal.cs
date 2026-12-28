using DeckFlow.Core.Agent;

namespace DeckFlow.Studio.Models.Agent;

/// <summary>A candidate revision and its review metadata.</summary>
/// <param name="PreviewId">The proposal preview identifier.</param>
/// <param name="BaseRevisionId">The source revision identifier.</param>
/// <param name="CandidateRevisionId">The candidate revision identifier.</param>
/// <param name="Adds">The candidate additions.</param>
/// <param name="Removes">The candidate removals.</param>
/// <param name="IsEligible">Whether the candidate is eligible.</param>
/// <param name="IsStale">Whether the preview is stale.</param>
/// <param name="GateStatus">The overall gate status for display.</param>
/// <param name="Rationale">The user-visible rationale.</param>
public sealed record AgentWorkbenchProposal(
    string PreviewId,
    string BaseRevisionId,
    string CandidateRevisionId,
    IReadOnlyList<AgentCardChange> Adds,
    IReadOnlyList<AgentCardChange> Removes,
    bool IsEligible,
    bool IsStale,
    AgentDisplayStatus GateStatus,
    string Rationale)
{
    /// <summary>The hash of the stored preview artifact, when available.</summary>
    public string? BlobHash { get; init; }

    /// <summary>The decision status of the proposal.</summary>
    public AgentStoredProposalStatus Status { get; init; }

    /// <summary>Whether the undecided proposal belongs to the current round.</summary>
    public bool IsInRound { get; init; } = true;

    /// <summary>The revision that superseded this proposal, when applicable.</summary>
    public string? SupersededByLabel { get; init; }

    /// <summary>When the decision was recorded, if known.</summary>
    public DateTimeOffset? DecidedAt { get; init; }

    /// <summary>The recorded decision rationale, if any.</summary>
    public string? DecisionReason { get; init; }

    /// <summary>The recorded decision outcome, if known.</summary>
    public AgentProposalDecisionOutcome? DecisionOutcome { get; init; }

    /// <summary>The number of measured goals that were met before the proposal.</summary>
    public int GoalsMetBefore { get; init; }

    /// <summary>The number of measured goals met by the candidate.</summary>
    public int GoalsMetAfter { get; init; }

    /// <summary>The number of goals other than strategic assessments.</summary>
    public int GoalsMeasured { get; init; }

    /// <summary>The number of measured goals without a recorded before value.</summary>
    public int GoalsNotKnownBefore { get; init; }

    /// <summary>Optional display label for the base revision identifier.</summary>
    public string? BaseRevisionLabel { get; init; }

    /// <summary>Optional display label for the candidate revision identifier.</summary>
    public string? CandidateRevisionLabel { get; init; }

    /// <summary>The affected goals.</summary>
    public IReadOnlyList<AgentEvaluationRow> Goals { get; init; } = [];

    /// <summary>The candidate validation gates and constraints.</summary>
    public IReadOnlyList<AgentEvaluationRow> Gates { get; init; } = [];

    /// <summary>The measured evidence.</summary>
    public IReadOnlyList<string> MeasuredEvidence { get; init; } = [];

    /// <summary>The qualitative judgments.</summary>
    public IReadOnlyList<string> QualitativeJudgment { get; init; } = [];

    /// <summary>The missing evidence.</summary>
    public IReadOnlyList<string> Unknowns { get; init; } = [];

    /// <summary>The strategic goals with an unknown result, without their judgment text.</summary>
    public IReadOnlyList<AgentEvaluationRow> UnknownStrategicGoals { get; init; } = [];

    /// <summary>The failed and unknown evaluation rows that take precedence over other blocks.</summary>
    internal AgentAcceptBlock? EvaluationCountsBlock { get; init; }

    /// <summary>The acceptance policy's stale-base or evaluation block.</summary>
    internal AgentAcceptBlock? AcceptancePolicyBlock { get; init; }

    /// <summary>The trade-offs.</summary>
    public IReadOnlyList<string> TradeOffs { get; init; } = [];

    /// <summary>The available evidence references.</summary>
    public IReadOnlyList<string> EvidenceSources { get; init; } = [];

    /// <summary>The evidence references cited by qualitative judgments.</summary>
    public IReadOnlyList<string> JudgmentEvidenceSources { get; init; } = [];
}
