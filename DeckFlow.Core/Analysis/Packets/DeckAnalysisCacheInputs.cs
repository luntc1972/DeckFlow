namespace DeckFlow.Core.Analysis.Packets;

/// <summary>Defines deck, option, platform, and question inputs for a deck-analysis packet cache key.</summary>
internal sealed record DeckAnalysisCacheInputs(
    string Commander,
    string NormalizedDeckSource,
    bool IncludeCardVersions,
    bool IncludeCandidateReferencesInAnalysis,
    string TargetAiPlatformKey,
    IReadOnlyList<string> SelectedQuestionIds);
