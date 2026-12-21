using DeckFlow.Core.Reporting;

namespace DeckFlow.Core.Knowledge;

/// <summary>
/// Represents the commander category lookup outcome.
/// </summary>
public sealed record CommanderCategoryResult(
    string CommanderName,
    IReadOnlyList<CategoryKnowledgeRow> Rows,
    IReadOnlyList<CommanderCategorySummary> Summaries,
    int HarvestedDeckCount,
    CardDeckTotals CardDeckTotals);
