namespace DeckFlow.CLI.Agent;

internal sealed record ObservedSwapOpponentDifference(
    int OpponentDelay, ObservedSwapPoints WinRateDifference);
