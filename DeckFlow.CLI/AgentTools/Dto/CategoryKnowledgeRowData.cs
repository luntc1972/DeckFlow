namespace DeckFlow.CLI.AgentTools.Dto;

/// <summary>A card's observed category and deck coverage.</summary>
internal sealed record CategoryKnowledgeRowData(string Category, string CardName, int Count, int DeckCount);
