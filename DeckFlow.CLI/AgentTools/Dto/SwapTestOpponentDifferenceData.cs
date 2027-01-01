namespace DeckFlow.CLI.AgentTools.Dto;

/// <summary>Win rate difference for one opponent delay.</summary>
internal sealed record SwapTestOpponentDifferenceData(
    int OpponentDelay, SwapTestPointsData WinRateDifference);
