namespace DeckFlow.CLI.AgentTools.Dto;

/// <summary>A legal discovery candidate and its ranking evidence.</summary>
public sealed record DiscoveryCandidateData(
    string Name,
    string? OracleId,
    string? ScryfallId,
    double ManaValue,
    string TypeLine,
    string? OracleText,
    IReadOnlyList<string> ColorIdentity,
    string CommanderLegality,
    IReadOnlyList<string> Roles,
    IReadOnlyList<string> Evidence,
    int CommanderObservationCount,
    int MaxCategoryDeckCount,
    IReadOnlyList<string> CommanderCategories);
