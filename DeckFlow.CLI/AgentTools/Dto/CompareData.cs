namespace DeckFlow.CLI.AgentTools.Dto;

/// <summary>Plain deck-comparison data returned alongside the comparison prompt packet.</summary>
public sealed record CompareData(
    string DeckAListText,
    string DeckBListText,
    string DeckAComboText,
    string DeckBComboText,
    string? ResolvedDeckACommander,
    string? ResolvedDeckBCommander,
    string ComparisonContextText,
    string ComparisonSchemaJson,
    string FollowUpPromptText);
