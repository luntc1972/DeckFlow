namespace DeckFlow.Web.Services;

/// <summary>
/// Contains the text artifacts produced by a deck comparison.
/// </summary>
/// <param name="DeltaText">Cards to import into the target deck.</param>
/// <param name="FullImportText">Complete deck import text for the target system.</param>
/// <param name="ReportText">Human-readable reconciliation report.</param>
/// <param name="InstructionsText">Instructions for applying changes in the target system.</param>
public sealed record DeckSyncOutputs(string DeltaText, string FullImportText, string ReportText, string InstructionsText);
