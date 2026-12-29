using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;

namespace DeckFlow.Studio.Models.Agent;

/// <summary>Read model for the selected run.</summary>
/// <param name="IsPreview">Whether the snapshot contains sample data.</param>
/// <param name="Run">The selected run and its current revision.</param>
/// <param name="Deck">The current deck rows.</param>
/// <param name="Proposals">The proposals associated with the run.</param>
/// <param name="Gates">The validation gates.</param>
/// <param name="Goals">The evaluated goals.</param>
/// <param name="Budget">The usage and limit of each tracked operation.</param>
/// <param name="Revisions">The known revision lineage.</param>
/// <param name="Messages">The visible conversation entries.</param>
public sealed record AgentWorkbenchSnapshot(
    bool IsPreview,
    AgentRunHeader Run,
    IReadOnlyList<AgentDeckCardRow> Deck,
    IReadOnlyList<AgentWorkbenchProposal> Proposals,
    IReadOnlyList<AgentEvaluationRow> Gates,
    IReadOnlyList<AgentEvaluationRow> Goals,
    IReadOnlyList<AgentBudgetCounter> Budget,
    IReadOnlyList<AgentRevisionEntry> Revisions,
    IReadOnlyList<AgentConversationMessage> Messages)
{
    /// <summary>The latest recorded decision associated with a proposal.</summary>
    public AgentLastDecision? LastDecision { get; init; }

    /// <summary>The latest decision refusal shown for this run.</summary>
    public AgentDecisionRefusal? DecisionRefusal { get; init; }

    /// <summary>The number of pending proposals in the current round.</summary>
    public int UndecidedCount => Proposals.Count(proposal => proposal.IsInRound && proposal.Status == AgentStoredProposalStatus.Pending);

    /// <summary>Operations observed for this run.</summary>
    public IReadOnlyList<AgentActivityEntry> Activity { get; init; } = [];

    /// <summary>Available revision comparisons in engine order.</summary>
    public IReadOnlyList<AgentRevisionComparison> Comparisons { get; init; } = [];

    /// <summary>Display-safe tool summaries supplied by the adapter.</summary>
    public IReadOnlyList<string> SanitizedToolEnvelopes { get; init; } = [];

    /// <summary>The conversation turn state.</summary>
    public string? TurnState { get; init; }

    /// <summary>Gets the card detail state for the revision.</summary>
    public AgentCardDetailState CardDetailState { get; init; }

    /// <summary>Gets whether category data was available when the run was initialized.</summary>
    public bool CategoryDataAvailable { get; init; }

    /// <summary>Whether the deck rows belong to the current revision.</summary>
    public bool HasCurrentDeck { get; init; } = true;

    /// <summary>The current revision decision status when reported.</summary>
    public AgentDisplayStatus CurrentRevisionStatus { get; init; } = AgentDisplayStatus.Unknown;

    /// <summary>Open uncertainties reported by the finish workflow.</summary>
    public IReadOnlyList<string> FinishEvidenceGaps { get; init; } = [];

    /// <summary>The identifier of the current deck revision.</summary>
    public string? CurrentRevisionId { get; init; }
    /// <summary>The identifier of the final revision selected by the run, when available.</summary>
    public Guid? SelectedFinalRevisionId { get; init; }
    /// <summary>The reason evaluation stopped, when reported.</summary>
    public AgentEvaluationStoppingReason? StoppingReason { get; init; }
    /// <summary>The run requirements that remain unsatisfied, or null when not supplied.</summary>
    public IReadOnlyList<AgentUnmetRequirement>? UnmetGoals { get; init; }
    /// <summary>The maximum duration allowed by the run budget.</summary>
    public TimeSpan DurationLimit { get; init; }
    /// <summary>The duration already used from the run budget.</summary>
    public TimeSpan DurationUsed { get; init; }
    /// <summary>The duration still available in the run budget.</summary>
    public TimeSpan DurationRemaining { get; init; }
    /// <summary>The feature flags enabled for the run.</summary>
    public IReadOnlyList<string> EnabledFlags { get; init; } = [];
    /// <summary>The validation gates the run has yet to verify.</summary>
    public IReadOnlyList<AgentEvaluationRow> UnverifiedGates { get; init; } = [];
    /// <summary>Whether invalid settings prevented a goldfish observation.</summary>
    public bool GoldfishNotApplicable { get; init; }
    /// <summary>The observations collected for the run.</summary>
    public IReadOnlyList<AgentEvidenceItem> Evidence { get; init; } = [];

    /// <summary>Gets the latest unsuccessful observation or comparison message, when supplied.</summary>
    public string? EvidenceFailure { get; init; }
}
