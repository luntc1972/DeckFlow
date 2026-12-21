using DeckFlow.Core.Exporting;
using DeckFlow.Core.Models;
using DeckFlow.Core.Reporting;

namespace DeckFlow.Core.Diffing;

/// <summary>
/// Builds the text artifacts shared by deck-sync callers.
/// </summary>
public static class DeckSyncOutputBuilder
{
    /// <summary>
    /// Formats a comparison using the requested direction, matching mode, and category mode.
    /// </summary>
    /// <param name="request">Options used for the comparison.</param>
    /// <param name="result">Loaded entries and the diff to format.</param>
    /// <returns>The delta, full import, report, and target instructions.</returns>
    public static DeckSyncOutputs Build(DeckDiffRequest request, DeckSyncResult result)
    {
        var sourceEntries = DeckSyncSupport.GetSourceEntries(request.Direction, result.LoadedDecks);
        var targetEntries = DeckSyncSupport.GetTargetEntries(request.Direction, result.LoadedDecks);
        var sourceSystem = DeckSyncSupport.GetSourceSystem(request.Direction);
        var targetSystem = DeckSyncSupport.GetTargetSystem(request.Direction);
        var diff = result.Diff;

        return new DeckSyncOutputs(
            DeltaExporter.ToText(diff.ToAdd.ToList(), targetSystem),
            FullImportExporter.ToText(sourceEntries, targetEntries, request.Mode, targetSystem, diff.PrintingConflicts, request.CategorySyncMode),
            ReconciliationReporter.ToText(diff, sourceSystem, targetSystem),
            ReconciliationReporter.GetInstructions(targetSystem));
    }
}
