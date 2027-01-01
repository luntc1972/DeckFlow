using System.Text.Json.Serialization;
using DeckFlow.CLI.AgentTools.Dto;

namespace DeckFlow.CLI.Agent;

internal sealed record ObservedSwapMeasurement(
    double CurrentWinPercent, double VariantWinPercent, double DifferencePercentagePoints, double MarginPercentagePoints,
    SwapTestTurnsData CappedAverageWinTurnDifference, IReadOnlyList<SwapTestOpponentDifferenceData> OpponentWinRateDifferences,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ObservedSwapPairedEvidence? PairedHeadline,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ObservedSwapPairedEvidence? PairedNormalPace);
