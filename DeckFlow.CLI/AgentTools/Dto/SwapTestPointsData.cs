namespace DeckFlow.CLI.AgentTools.Dto;

/// <summary>Win rate difference and its margin, both in percentage points.</summary>
internal sealed record SwapTestPointsData(
    double DifferencePercentagePoints, double MarginPercentagePoints);
