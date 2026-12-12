namespace DeckFlow.CLI.AgentTools.Dto;

/// <summary>Commander category knowledge and harvest coverage.</summary>
public sealed record CommanderCategoriesData(
    string CommanderName,
    IReadOnlyList<CategoryKnowledgeRowData> Rows,
    IReadOnlyList<CommanderCategorySummaryData> Summaries,
    int HarvestedDeckCount,
    CardDeckTotalsData CardDeckTotals);
