namespace DeckFlow.Core.Reporting;

/// <summary>
/// Filtered category rows for one commander plus the per-category deck counts derived from those same rows.
/// </summary>
/// <param name="Rows">Filtered commander category rows, in aggregate order.</param>
/// <param name="DeckCountsByCanonicalKey">Distinct deck counts keyed by canonical category label.</param>
public sealed record CommanderCategoryKnowledge(
    IReadOnlyList<CategoryKnowledgeRow> Rows,
    IReadOnlyDictionary<string, int> DeckCountsByCanonicalKey);
