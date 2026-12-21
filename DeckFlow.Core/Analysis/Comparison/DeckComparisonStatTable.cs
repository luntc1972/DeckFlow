namespace DeckFlow.Core.Analysis.Comparison;

/// <summary>
/// A display-ready deck comparison table.
/// </summary>
/// <param name="DeckALabel">Baseline deck name.</param>
/// <param name="DeckBLabel">Comparison deck name.</param>
/// <param name="Rows">Ordered statistical comparison rows.</param>
public sealed record DeckComparisonStatTable(
    string DeckALabel,
    string DeckBLabel,
    IReadOnlyList<DeckComparisonStatRow> Rows);
