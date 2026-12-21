namespace DeckFlow.Core.Analysis.Comparison;

/// <summary>Defines the canonical deck lists and request inputs for a deck-comparison packet cache key.</summary>
internal sealed record DeckComparisonCacheInputs(
    string NormalizedDeckASource,
    string NormalizedDeckBSource,
    string DeckABracket,
    string DeckBBracket,
    string TargetAiPlatformKey,
    int? DeckABracketTier,
    int? DeckBBracketTier,
    string DeckAName,
    string DeckBName,
    int WorkflowStep);
