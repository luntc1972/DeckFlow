namespace DeckFlow.CLI.Agent;

/// <summary>Structured changes between two stored decks.</summary>
/// <param name="ToAdd">Entries to add to the target deck.</param>
/// <param name="CountMismatch">Entries with differing quantities.</param>
/// <param name="OnlyInArchidekt">Entries present only in the target deck.</param>
/// <param name="PrintingConflicts">Conflicting printings in the compared deck entries.</param>
public sealed record ObservedDiff(
    IReadOnlyList<ObservedDeckEntry> ToAdd,
    IReadOnlyList<ObservedDeckEntry> CountMismatch,
    IReadOnlyList<ObservedDeckEntry> OnlyInArchidekt,
    IReadOnlyList<ObservedPrintingConflict> PrintingConflicts);
