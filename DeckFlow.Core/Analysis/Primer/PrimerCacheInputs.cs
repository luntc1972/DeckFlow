namespace DeckFlow.Core.Analysis.Primer;

/// <summary>Defines commander, deck, bracket, style, sections, and platform state for a primer packet cache key.</summary>
internal sealed record PrimerCacheInputs(
    string Commander,
    string NormalizedDeckSource,
    string TargetBracket,
    bool CedhIntent,
    PrimerOutputStyle PrimerStyle,
    IReadOnlyList<string> SelectedSectionIds,
    bool GeminiEnabled);
