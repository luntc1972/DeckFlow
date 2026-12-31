using DeckFlow.Core.Goldfish.Swaps;

namespace DeckFlow.CLI.AgentTools.Dto;

internal sealed class SwapTestMeasurementData(SwapMeasurement measurement, int turn)
{
    public double CurrentWinPercent { get; } = 100 * measurement.SoloBefore.CumulativeWins[turn - 1] / measurement.SoloBefore.Games;
    public double VariantWinPercent { get; } = 100 * measurement.SoloAfter.CumulativeWins[turn - 1] / measurement.SoloAfter.Games;
    public double DifferencePercentagePoints { get; } = 100 * measurement.Headline.Mean;
    public double MarginPercentagePoints { get; } = 100 * measurement.Headline.Margin;
    public SwapTestTurnsData CappedAverageWinTurnDifference { get; } =
        new(measurement.CappedWinTurn.Mean, measurement.CappedWinTurn.Margin);
    public IReadOnlyList<SwapTestOpponentDifferenceData> OpponentWinRateDifferences { get; } = measurement.Opponents
        .Select(result => new SwapTestOpponentDifferenceData(result.Delay, SwapTestData.Points(result.WinRate))).ToArray();
}
