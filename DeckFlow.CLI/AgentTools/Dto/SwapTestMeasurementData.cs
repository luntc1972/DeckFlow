using DeckFlow.Core.Goldfish.Swaps;

namespace DeckFlow.CLI.AgentTools.Dto;

internal sealed class SwapTestMeasurementData(SwapMeasurement measurement, int turn)
{
    public double CurrentWinPercent { get; } = 100 * measurement.SoloBefore.CumulativeWins[turn - 1] / measurement.SoloBefore.Games;
    public double VariantWinPercent { get; } = 100 * measurement.SoloAfter.CumulativeWins[turn - 1] / measurement.SoloAfter.Games;
    public double DifferencePercentagePoints { get; } = 100 * measurement.Headline.Mean;
    public double MarginPercentagePoints { get; } = 100 * measurement.Headline.Margin;
    public object CappedAverageWinTurnDifference { get; } = new
    {
        DifferenceTurns = measurement.CappedWinTurn.Mean,
        MarginTurns = measurement.CappedWinTurn.Margin,
    };
    internal IReadOnlyList<(int Delay, SwapDifference WinRate)> Opponents { get; } = measurement.Opponents;

    public IReadOnlyList<object> OpponentWinRateDifferences { get; } = measurement.Opponents
        .Select(result => (object)new { OpponentDelay = result.Delay, WinRateDifference = SwapTestData.Points(result.WinRate) }).ToArray();
}
