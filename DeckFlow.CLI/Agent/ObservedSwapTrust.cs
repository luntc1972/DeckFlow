namespace DeckFlow.CLI.Agent;

internal sealed record ObservedSwapTrust(
    IReadOnlyList<ObservedSwapCombo> SupportedCombos, IReadOnlyList<ObservedSwapSkippedCombo> SkippedCombos,
    IReadOnlyList<ObservedSwapAddedSkippedCombo> AddedSkippedCombos, ObservedSwapCoverage Coverage,
    IReadOnlyList<ObservedSwapCardReading> SwappedCards);
