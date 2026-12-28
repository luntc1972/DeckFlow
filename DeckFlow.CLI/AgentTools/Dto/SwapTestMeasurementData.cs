using System.Text.Json.Serialization;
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

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PairedEvidenceData? PairedHeadline { get; } =
        measurement.PairedHeadline is { } headline ? new(headline) : null;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PairedEvidenceData? PairedNormalPace { get; } =
        measurement.PairedNormalPace is { } normal ? new(normal) : null;

    public IReadOnlyList<object> OpponentWinRateDifferences { get; } = measurement.Opponents
        .Select(result => (object)new { OpponentDelay = result.Delay, WinRateDifference = SwapTestData.Points(result.WinRate) }).ToArray();

    internal sealed class PairedEvidenceData(PairedWinEvidence evidence)
    {
        public int Games { get; } = evidence.Counts.Games;
        public int BothWin { get; } = evidence.Counts.BothWin;
        public int BeforeOnly { get; } = evidence.Counts.BeforeOnly;
        public int AfterOnly { get; } = evidence.Counts.AfterOnly;
        public int NeitherWin { get; } = evidence.Counts.NeitherWin;

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? AccessedEither { get; } = evidence.AccessedEither;

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public AccessedEvidenceData? AccessedOutcomes { get; } =
            evidence.AccessedOutcomes is { } counts ? new(counts.BothWin, counts.BeforeOnly, counts.AfterOnly, counts.NeitherWin) : null;

        public double LowerPercentagePoints { get; } = 100 * evidence.Interval.Lower;
        public double UpperPercentagePoints { get; } = 100 * evidence.Interval.Upper;
    }

    internal sealed record AccessedEvidenceData(int BothWin, int BeforeOnly, int AfterOnly, int NeitherWin);
}
