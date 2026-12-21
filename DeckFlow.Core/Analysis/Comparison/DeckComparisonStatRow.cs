namespace DeckFlow.Core.Analysis.Comparison;

/// <summary>
/// A display-ready statistical comparison row.
/// </summary>
/// <param name="Label">Stat label.</param>
/// <param name="DeckAValue">Baseline value.</param>
/// <param name="DeckBValue">Comparison value.</param>
/// <param name="Delta">Deck B minus Deck A.</param>
public sealed record DeckComparisonStatRow(
    string Label,
    string DeckAValue,
    string DeckBValue,
    string Delta);
