using System.Globalization;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;

namespace DeckFlow.Studio.Models.Agent;

/// <summary>Formats values for display in the Agent Workbench.</summary>
public static class AgentDisplayText
{
    /// <summary>Formats a non-negative duration as whole hours, minutes, and seconds.</summary>
    public static string Format(TimeSpan value)
    {
        value = value < TimeSpan.Zero ? TimeSpan.Zero : value;
        return string.Create(CultureInfo.InvariantCulture, $"{value.Ticks / TimeSpan.TicksPerHour}:{value.Minutes:00}:{value.Seconds:00}");
    }

    /// <summary>Returns the display label for the supplied value.</summary>
    public static string Format(AgentZone value) => value switch
    {
        AgentZone.MainDeck => "Main deck",
        AgentZone.CommandZone => "Commander",
        _ => "Unknown"
    };

    /// <summary>Returns the display label for the supplied value.</summary>
    public static string Format(AgentMode value) => value switch
    {
        AgentMode.Trim => "Trim",
        AgentMode.Tune => "Tune",
        AgentMode.Build => "Build",
        AgentMode.Analyze => "Analyze",
        _ => "Unknown"
    };

    /// <summary>Returns the display label for the supplied value.</summary>
    public static string Format(AgentPoolMode value) => value switch
    {
        AgentPoolMode.OriginalOnly => "Original cards only",
        AgentPoolMode.ApprovedList => "Approved list",
        AgentPoolMode.AllLegal => "All legal cards",
        _ => "Unknown"
    };

    /// <summary>Returns the display label for the supplied value.</summary>
    public static string Format(AgentGoalUnit value) => value switch
    {
        AgentGoalUnit.None => "—",
        AgentGoalUnit.Count => "count",
        AgentGoalUnit.PercentagePoints => "percentage points",
        _ => "Unknown"
    };

    /// <summary>Returns the display label for the supplied value.</summary>
    public static string Format(AgentProvider value) => value switch
    {
        AgentProvider.Local => "Local",
        AgentProvider.ProductionCategories => "Production categories",
        AgentProvider.Scryfall => "Scryfall",
        AgentProvider.Spellbook => "Spellbook",
        AgentProvider.Edhrec => "EDHREC",
        _ => "Unknown"
    };

    /// <summary>Returns the display label for the supplied value.</summary>
    public static string Format(AgentEvidenceStatus value) => value switch
    {
        AgentEvidenceStatus.Available => "Available",
        AgentEvidenceStatus.Unsupported => "Unsupported",
        AgentEvidenceStatus.NoData => "No data reported",
        AgentEvidenceStatus.Unavailable => "Evidence unavailable",
        AgentEvidenceStatus.Partial => "Partial coverage",
        AgentEvidenceStatus.BudgetExpired => "Budget expired",
        AgentEvidenceStatus.Stale => "Stale",
        AgentEvidenceStatus.Blocked => "Blocked",
        _ => "Unknown"
    };

    /// <summary>Returns the display label for the supplied value.</summary>
    public static string Format(AgentEvidenceFreshness value) => value switch
    {
        AgentEvidenceFreshness.Unknown => "Unknown",
        AgentEvidenceFreshness.Fresh => "Fresh",
        AgentEvidenceFreshness.Stale => "Stale",
        _ => "Unknown"
    };

    /// <summary>Returns the display label for the supplied value.</summary>
    public static string Format(AgentEvidenceCompleteness value) => value switch
    {
        AgentEvidenceCompleteness.Unknown => "Unknown",
        AgentEvidenceCompleteness.Complete => "Complete",
        AgentEvidenceCompleteness.Partial => "Partial",
        _ => "Unknown"
    };

    /// <summary>Returns the display label for the supplied value.</summary>
    public static string Format(AgentEvaluationStoppingReason value) => value switch
    {
        AgentEvaluationStoppingReason.AlreadySatisfied => "Already satisfied",
        AgentEvaluationStoppingReason.Satisfied => "Satisfied",
        AgentEvaluationStoppingReason.Blocked => "Blocked",
        AgentEvaluationStoppingReason.Exhausted => "Exhausted",
        AgentEvaluationStoppingReason.NoImprovementAmongEvaluated => "No improvement among evaluated options",
        AgentEvaluationStoppingReason.BlockedInfeasible => "Blocked as infeasible",
        _ => "Unknown"
    };

    /// <summary>Returns the display label for the supplied value.</summary>
    public static string Format(AgentDisplayStatus value) => value switch
    {
        AgentDisplayStatus.Pass => "Pass",
        AgentDisplayStatus.Fail => "Fail",
        AgentDisplayStatus.Unknown => "Unknown",
        AgentDisplayStatus.NotApplicable => "Not applicable",
        AgentDisplayStatus.Inherited => "Inherited",
        AgentDisplayStatus.Provisional => "Provisional",
        AgentDisplayStatus.NoMeasuredImprovement => "No measured improvement",
        AgentDisplayStatus.NoData => "No data (verified)",
        AgentDisplayStatus.Unavailable => "Not available",
        AgentDisplayStatus.Assessed => "Assessed",
        _ => "Unknown"
    };

    /// <summary>Returns the display label for the supplied value.</summary>
    public static string Format(AgentWorkbenchRunState value) => value switch
    {
        AgentWorkbenchRunState.Active => "Active",
        AgentWorkbenchRunState.Finalized => "Finalized",
        AgentWorkbenchRunState.BudgetExhausted => "Budget exhausted",
        AgentWorkbenchRunState.DeadlineExpired => "Deadline expired",
        _ => "Unknown"
    };

    /// <summary>Returns the display label for the supplied value.</summary>
    public static string Format(AgentAutonomyLevel value) => value switch
    {
        AgentAutonomyLevel.Advisory => "Advisory",
        AgentAutonomyLevel.ApprovalRequired => "Approval required",
        AgentAutonomyLevel.SupervisedOptimization => "Supervised optimization",
        _ => "Unknown"
    };

    /// <summary>Returns the display label for the supplied value.</summary>
    public static string Format(AgentGoalKind value) => value switch
    {
        AgentGoalKind.Castability => "Castability",
        AgentGoalKind.RoleCount => "Role count",
        AgentGoalKind.DeckCount => "Deck count",
        AgentGoalKind.RequiredPackage => "Required package",
        AgentGoalKind.StrategicAssessment => "Strategic assessment",
        AgentGoalKind.Bracket => "Bracket",
        _ => "Unknown"
    };

    /// <summary>Returns the display label for the supplied value.</summary>
    public static string Format(AgentCandidateBoardKind value) => value switch
    {
        AgentCandidateBoardKind.Maybeboard => "Maybeboard",
        AgentCandidateBoardKind.Sideboard => "Sideboard",
        AgentCandidateBoardKind.Considering => "Considering",
        _ => "Unknown"
    };

    /// <summary>Returns the display label for the supplied value.</summary>
    public static string Format(AgentDraftDeckSourceKind value) => value switch
    {
        AgentDraftDeckSourceKind.Url => "Deck URL",
        AgentDraftDeckSourceKind.DecklistText => "Pasted decklist",
        _ => "Unknown"
    };

    /// <summary>Returns the display label for the supplied value.</summary>
    public static string Format(AgentProviderData value) => value switch
    {
        AgentProviderData.CardName => "Card name",
        AgentProviderData.CommanderName => "Commander name",
        AgentProviderData.CardId => "Card ID",
        _ => "Unknown"
    };

    /// <summary>Returns the display label for the supplied value.</summary>
    public static string Format(AgentObservationTool value) => value switch
    {
        AgentObservationTool.CommanderCategories => "Commander categories",
        AgentObservationTool.Discover => "Discover",
        AgentObservationTool.Candidates => "Candidates",
        AgentObservationTool.Spellbook => "Spellbook",
        AgentObservationTool.CutLab => "Cut lab",
        AgentObservationTool.ManaBase => "Mana base",
        AgentObservationTool.Bracket => "Bracket",
        AgentObservationTool.Analysis => "Analysis",
        AgentObservationTool.Compare => "Compare",
        AgentObservationTool.Diff => "Diff",
        AgentObservationTool.CategorySuggest => "Category suggestions",
        AgentObservationTool.Goldfish => "Goldfish",
        AgentObservationTool.SwapTest => "Swap test",
        _ => "Unknown"
    };

    /// <summary>Returns the display label for the supplied value.</summary>
    public static string Format(AgentWorkbenchOperation value) => value switch
    {
        AgentWorkbenchOperation.DraftRunSpec => "Draft run specification",
        AgentWorkbenchOperation.Initialize => "Initialize",
        AgentWorkbenchOperation.Status => "Status",
        AgentWorkbenchOperation.Observe => "Observe",
        AgentWorkbenchOperation.Discover => "Discover",
        AgentWorkbenchOperation.Preview => "Preview",
        AgentWorkbenchOperation.Apply => "Apply",
        AgentWorkbenchOperation.Reject => "Reject",
        AgentWorkbenchOperation.Rollback => "Rollback",
        AgentWorkbenchOperation.Import => "Import",
        AgentWorkbenchOperation.CompareAnalyze => "Compare Analyze versions",
        AgentWorkbenchOperation.CompareRevisions => "Compare revisions",
        AgentWorkbenchOperation.Finish => "Finish",
        AgentWorkbenchOperation.Ruling => "Card rulings",
        _ => "Unknown"
    };
}
