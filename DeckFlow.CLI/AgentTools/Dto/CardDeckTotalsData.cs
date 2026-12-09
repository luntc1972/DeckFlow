using DeckFlow.Core.Reporting;

namespace DeckFlow.CLI.AgentTools.Dto;

/// <summary>Deck totals across all boards and by board.</summary>
internal sealed record CardDeckTotalsData(int TotalDeckCount, IReadOnlyDictionary<string, int> BoardDeckCounts)
{
    internal static CardDeckTotalsData From(CardDeckTotals totals) => new(totals.TotalDeckCount, totals.BoardDeckCounts);
}
