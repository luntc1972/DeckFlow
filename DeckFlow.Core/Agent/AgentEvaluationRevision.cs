using System.Text.Json.Serialization;

namespace DeckFlow.Core.Agent;

/// <summary>A revision and the evidence supplied for it by the caller.</summary>
public sealed record AgentEvaluationRevision
{
    /// <summary>Gets the caller's original goal evidence when the assessed map includes measurements.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<int, AgentEvidence<AgentGoalObservation>>? CallerGoalEvidence { get; init; }

    /// <summary>Gets producer omission reasons for goals without caller evidence.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<int, string>? GoalEvidenceOmissions { get; init; }

    internal IReadOnlyDictionary<int, string>? GoalEvidenceReuseNotices { get; init; }

    /// <summary>The exact deck and intent revisions being evaluated.</summary>
    public required AgentDeckRevision Revision { get; init; }

    /// <summary>Common deck validation produced for this revision under the same run seal.</summary>
    public required AgentDeckValidationResult Validation { get; init; }

    /// <summary>Normalized observations keyed by each goal's zero-based position in the sealed goal list.</summary>
    public IReadOnlyDictionary<int, AgentEvidence<AgentGoalObservation>> GoalEvidence { get; init; } =
        new Dictionary<int, AgentEvidence<AgentGoalObservation>>();

    /// <summary>Optional revision-bound Spellbook inventory used to verify sealed packages.</summary>
    public AgentEvidence<AgentComboInventory>? PackageEvidence { get; init; }

    /// <summary>
    /// Exact candidate validation issues verified by the revision workflow to satisfy conform against the
    /// immediate parent, including strict reduction in offending quantity. Applies only to non-final proposals.
    /// </summary>
    public IReadOnlyList<AgentDeckValidationIssue> InheritedViolations { get; init; } = [];
}
