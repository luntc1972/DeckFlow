using System.Text.Json.Serialization;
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

    internal IReadOnlyList<(int Delay, SwapDifference WinRate)> Opponents { get; } = measurement.Opponents;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SwapTestPairedEvidenceData? PairedHeadline { get; } =
        measurement.PairedHeadline is { } headline ? new(headline) : null;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SwapTestPairedEvidenceData? PairedNormalPace { get; } =
        measurement.PairedNormalPace is { } normal ? new(normal) : null;
}
