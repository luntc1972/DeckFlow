using DeckFlow.Core.Agent;
using DeckFlow.Core.Exporting;
using DeckFlow.Core.Models;
using DeckFlow.Core.Normalization;
using AgentCardDetailState = DeckFlow.Core.Agent.Workbench.AgentCardDetailState;

namespace DeckFlow.Studio.Models.Agent;

/// <summary>A local export of a specific deck revision.</summary>
public sealed record AgentRevisionExport
{
    /// <summary>The exported revision identifier.</summary>
    public string RevisionId { get; init; } = "";

    /// <summary>The known validation status.</summary>
    public AgentDisplayStatus Status { get; init; } = AgentDisplayStatus.Unknown;

    /// <summary>The exact revision deck rows.</summary>
    public IReadOnlyList<AgentDeckCardRow> Deck { get; init; } = [];

    /// <summary>The availability of card details recorded for the run.</summary>
    public AgentCardDetailState CardDetailState { get; init; }

    /// <summary>Whether the run stored category data.</summary>
    public bool CategoryDataAvailable { get; init; }

    /// <summary>The unmet goals or requirements.</summary>
    public IReadOnlyList<string> UnmetGoals { get; init; } = [];

    /// <summary>The open evidence gaps.</summary>
    public IReadOnlyList<string> EvidenceGaps { get; init; } = [];

    /// <summary>The recorded stopping reason.</summary>
    public AgentEvaluationStoppingReason? StoppingReason { get; init; }

    /// <summary>Returns the revision decklist as Moxfield import text.</summary>
    public string GetMoxfieldText()
    {
        // Match the CLI agent report so both exports produce the same import text.
        var entries = Deck.Select(card => new DeckEntry
        {
            Name = card.Name,
            NormalizedName = CardNormalizer.Normalize(card.Name),
            Quantity = card.Quantity,
            Board = card.Zone == AgentZone.CommandZone ? "commander" : "mainboard"
        }).ToList();

        return MoxfieldTextExporter.ToText(entries, includeCommanderSection: true);
    }

    /// <summary>Projects the already-loaded current revision for local export.</summary>
    /// <param name="snapshot">The snapshot supplying the decklist and warnings.</param>
    public static AgentRevisionExport? FromSnapshot(AgentWorkbenchSnapshot snapshot)
    {
        if (!snapshot.HasCurrentDeck)
        {
            return null;
        }

        var isSelectedFinal = snapshot.SelectedFinalRevisionId is { } selectedRevision
            && selectedRevision.ToString() == snapshot.CurrentRevisionId;
        var gates = snapshot.Gates.Concat(snapshot.UnverifiedGates).ToArray();
        var evidenceGaps = ExportEvidenceGaps(snapshot, snapshot.CurrentRevisionId, gates, isSelectedFinal);

        return new()
        {
            RevisionId = snapshot.CurrentRevisionId ?? snapshot.Run.CurrentRevisionLabel,
            Deck = snapshot.Deck,
            CardDetailState = snapshot.CardDetailState,
            CategoryDataAvailable = snapshot.CategoryDataAvailable,
            Status = ExportStatus(gates, snapshot.CurrentRevisionStatus == AgentDisplayStatus.Fail, isSelectedFinal,
                snapshot.StoppingReason, snapshot.UnmetGoals is { Count: 0 }, snapshot.UnverifiedGates.Count > 0, evidenceGaps),
            UnmetGoals = snapshot.UnmetGoals?.Select(goal => FormatUnmetGoal(goal.Kind, goal.Reason)).ToArray() ?? [],
            EvidenceGaps = evidenceGaps,
            StoppingReason = snapshot.StoppingReason
        };
    }

    internal static string FormatUnmetGoal(AgentGoalKind kind, string reason) => $"{AgentDisplayText.Format(kind)} · {reason}";

    internal const string UnreadableFinishEvidence = "Finish evidence could not be read.";

    internal static IReadOnlyList<string> FormatFinishUncertainties(int count) => count switch
    {
        0 => [],
        1 => ["The finish record lists 1 open uncertainty."],
        _ => [$"The finish record lists {count} open uncertainties."]
    };

    internal static IReadOnlyList<string> ExportEvidenceGaps(AgentWorkbenchSnapshot snapshot, string? revisionId,
        IReadOnlyList<AgentEvaluationRow> gates, bool isSelectedFinal) =>
        gates.Where(gate => gate.Status is AgentDisplayStatus.Unknown or AgentDisplayStatus.Provisional)
            .Select(gate => gate.Label)
            .Concat(snapshot.Evidence.Where(item => item.ObservedRevisionId.ToString() == revisionId && item.IsProvisional)
                .Select(item => $"{item.Tool} evidence is provisional."))
            .Concat(isSelectedFinal ? snapshot.FinishEvidenceGaps : []).Distinct().ToArray();

    internal static AgentDisplayStatus ExportStatus(IReadOnlyList<AgentEvaluationRow> gates, bool isRejected,
        bool isSelectedFinal, AgentEvaluationStoppingReason? stoppingReason, bool hasNoUnmetGoals,
        bool hasUnverifiedGates, IReadOnlyList<string> evidenceGaps)
    {
        if (isRejected || gates.Any(gate => gate.Status == AgentDisplayStatus.Fail))
        {
            return AgentDisplayStatus.Fail;
        }

        if (gates.Count == 0)
        {
            return AgentDisplayStatus.Unknown;
        }

        // Only a satisfied selected final revision with no unmet goals or evidence gaps can pass.
        // AgentEvaluationGates already represents validation failures and unknowns as gates.
        return isSelectedFinal
            && (stoppingReason is AgentEvaluationStoppingReason.Satisfied or AgentEvaluationStoppingReason.AlreadySatisfied)
            && hasNoUnmetGoals && !hasUnverifiedGates && evidenceGaps.Count == 0
            && gates.All(gate => gate.Status == AgentDisplayStatus.Pass)
            ? AgentDisplayStatus.Pass : AgentDisplayStatus.Provisional;
    }
}
