namespace DeckFlow.CLI.AgentTools.Dto;

/// <summary>Difference in capped average win turns and its margin.</summary>
internal sealed record SwapTestTurnsData(
    double DifferenceTurns, double MarginTurns);
