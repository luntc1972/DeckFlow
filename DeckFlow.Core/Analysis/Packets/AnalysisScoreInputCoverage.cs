namespace DeckFlow.Core.Analysis.Packets;

/// <summary>Scoring input coverage and resolved current-deck quantities.</summary>
/// <param name="ComboData">Coverage of the included-combo lookup.</param>
/// <param name="ResolvedCardCount">Total quantity of resolved current-deck cards, if known.</param>
/// <param name="RequiredCardCount">Total quantity of current-deck cards to resolve, if known.</param>
public sealed record AnalysisScoreInputCoverage(
    AnalysisComboDataCoverage ComboData,
    int? ResolvedCardCount,
    int? RequiredCardCount);
