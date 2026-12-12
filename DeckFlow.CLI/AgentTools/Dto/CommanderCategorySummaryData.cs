namespace DeckFlow.CLI.AgentTools.Dto;

/// <summary>Aggregated category coverage for a commander.</summary>
public sealed record CommanderCategorySummaryData(string Category, int Count, int DeckCount, double DeckShare);
