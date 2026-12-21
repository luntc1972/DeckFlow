namespace DeckFlow.Core.Analysis.Comparison;

/// <summary>
/// Returns the results of a deck-comparison packet build.
/// </summary>
public sealed record DeckComparisonResult(
    string InputSummary,
    string DeckAListText,
    string DeckBListText,
    string DeckAComboText,
    string DeckBComboText,
    string ComparisonContextText,
    string ComparisonPromptText,
    string FollowUpPromptText,
    string ComparisonSchemaJson,
    DeckComparisonResponse? ComparisonResponse,
    string? TimingSummary,
    string? ResolvedDeckACommander = null,
    string? ResolvedDeckBCommander = null,
    string? RequestContextText = null,
    DeckComparisonStatTable? StatTable = null);
