namespace DeckFlow.CLI.AgentTools.Dto;

/// <summary>A ranked category with deck and source coverage.</summary>
internal sealed record CategoryWeightRowData(string Category, int? DeckCount, int? Percent, int SourceCount, int SourceTotal);
