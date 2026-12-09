namespace DeckFlow.CLI.AgentTools.Dto;

/// <summary>Structured deck-primer outputs accompanying the selected prompt packet.</summary>
/// <param name="ResolvedCommanderName">Commander resolved from the imported deck.</param>
/// <param name="DecklistText">Normalized deck export text.</param>
/// <param name="DeckMultisetHash">Stable hash of deck card quantities.</param>
/// <param name="InputSummary">Summary of the deck and primer target.</param>
/// <param name="ImportWarning">Nonfatal import diagnostic, when present.</param>
public sealed record PrimerData(
    string? ResolvedCommanderName,
    string DecklistText,
    string DeckMultisetHash,
    string InputSummary,
    string? ImportWarning);
