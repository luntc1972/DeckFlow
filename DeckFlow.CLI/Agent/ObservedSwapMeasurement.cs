namespace DeckFlow.CLI.Agent;

internal sealed record ObservedSwapMeasurement(
    double CurrentWinPercent, double VariantWinPercent, double DifferencePercentagePoints, double MarginPercentagePoints,
    ObservedSwapTurns CappedAverageWinTurnDifference, IReadOnlyList<ObservedSwapOpponentDifference> OpponentWinRateDifferences);
