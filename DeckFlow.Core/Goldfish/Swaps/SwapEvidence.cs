namespace DeckFlow.Core.Goldfish.Swaps;

/// <summary>The readings and measurements available for a proposed swap.</summary>
public sealed record SwapEvidence(IReadOnlyList<SwapCardFacts> Out, IReadOnlyList<SwapCardFacts> In,
    SwapMeasurement? Measured, SwapMeasurement? Unfavourable, InteractionSummary Before, InteractionSummary After,
    bool UnsupportedComboBefore, bool UnsupportedComboAfter, IReadOnlyList<string> CommanderTexts, int HeadlineTurn);
