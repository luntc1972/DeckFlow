using DeckFlow.CLI.AgentTools.Dto;

namespace DeckFlow.CLI.Agent;

internal sealed record ObservedSwapMeasurement(
    double CurrentWinPercent, double VariantWinPercent, double DifferencePercentagePoints, double MarginPercentagePoints,
    SwapTestTurnsData CappedAverageWinTurnDifference, IReadOnlyList<SwapTestOpponentDifferenceData> OpponentWinRateDifferences);
