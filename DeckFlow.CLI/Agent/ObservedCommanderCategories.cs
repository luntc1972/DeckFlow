using DeckFlow.CLI.AgentTools.Dto;

namespace DeckFlow.CLI.Agent;

/// <summary>Commander category knowledge admitted to the session.</summary>
/// <param name="CommanderName">Commander used to query category knowledge.</param>
/// <param name="Rows">Sanitized category and card rows.</param>
/// <param name="Summaries">Sanitized aggregate categories.</param>
/// <param name="HarvestedDeckCount">Number of harvested decks represented in the data.</param>
/// <param name="CardDeckTotals">Aggregate deck totals by card.</param>
public sealed record ObservedCommanderCategories(
    string CommanderName,
    IReadOnlyList<ObservedCategoryKnowledgeRow> Rows,
    IReadOnlyList<ObservedCommanderCategorySummary> Summaries,
    int HarvestedDeckCount,
    CardDeckTotalsData CardDeckTotals);
