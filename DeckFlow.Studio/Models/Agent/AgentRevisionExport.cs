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
    public static AgentRevisionExport? FromSnapshot(AgentWorkbenchSnapshot snapshot) => !snapshot.HasCurrentDeck ? null : new()
    {
        RevisionId = snapshot.CurrentRevisionId ?? snapshot.Run.CurrentRevisionLabel,
        Deck = snapshot.Deck,
        CardDetailState = snapshot.CardDetailState,
        CategoryDataAvailable = snapshot.CategoryDataAvailable,
        Status = snapshot.CurrentRevisionStatus == AgentDisplayStatus.Fail
            ? AgentDisplayStatus.Fail : ExportStatus([.. snapshot.Gates, .. snapshot.UnverifiedGates]),
        UnmetGoals = snapshot.UnmetGoals?.Select(goal => FormatUnmetGoal(goal.Kind, goal.Reason)).ToArray() ?? [],
        EvidenceGaps = snapshot.Gates.Concat(snapshot.UnverifiedGates)
            .Where(gate => gate.Status is AgentDisplayStatus.Unknown or AgentDisplayStatus.Provisional)
            .Select(gate => gate.Label)
            .Concat(snapshot.Evidence.Where(item => item.ObservedRevisionId.ToString() == snapshot.CurrentRevisionId && item.IsProvisional)
                .Select(item => $"{item.Tool} evidence is provisional."))
            .Concat(snapshot.SelectedFinalRevisionId?.ToString() == snapshot.CurrentRevisionId
                ? snapshot.FinishEvidenceGaps : []).Distinct().ToArray(),
        StoppingReason = snapshot.StoppingReason
    };

    internal static string FormatUnmetGoal(AgentGoalKind kind, string reason) => $"{AgentDisplayText.Format(kind)} · {reason}";

    internal static AgentDisplayStatus ExportStatus(IReadOnlyList<AgentEvaluationRow> gates)
    {
        if (gates.Any(gate => gate.Status == AgentDisplayStatus.Fail))
        {
            return AgentDisplayStatus.Fail;
        }

        // Why: A list of passing gates does not independently establish export legality.
        return gates.Count == 0 ? AgentDisplayStatus.Unknown : AgentDisplayStatus.Provisional;
    }
}
