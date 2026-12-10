namespace DeckFlow.CLI.AgentTools.Dto;

/// <summary>Plain deck-analysis data returned alongside the analysis prompt packet.</summary>
public sealed record AnalysisData(
    string? ResolvedCommanderName,
    string DecklistText,
    string ReferenceText,
    string DeckProfileSchemaJson,
    string InputSummary,
    string? ImportWarning);
