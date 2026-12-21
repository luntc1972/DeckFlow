namespace DeckFlow.Core.Analysis.Comparison;

/// <summary>Defines both decks, brackets, and target platform for a deck-comparison packet cache key.</summary>
internal sealed record DeckComparisonCacheInputs(
    string NormalizedDeckASource,
    string NormalizedDeckBSource,
    string DeckABracket,
    string DeckBBracket,
    string TargetAiPlatformKey);
