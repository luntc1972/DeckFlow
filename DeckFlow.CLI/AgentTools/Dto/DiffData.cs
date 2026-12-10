using DeckFlow.Core.Models;

namespace DeckFlow.CLI.AgentTools.Dto;

/// <summary>Deck differences and shared sync text artifacts without loaded deck inputs.</summary>
public sealed record DiffData(
    IReadOnlyList<DeckEntry> ToAdd,
    IReadOnlyList<DeckEntry> CountMismatch,
    IReadOnlyList<DeckEntry> OnlyInArchidekt,
    IReadOnlyList<PrintingConflict> PrintingConflicts,
    string DeltaText,
    string FullImportText,
    string ReportText,
    string InstructionsText);
