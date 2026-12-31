namespace DeckFlow.CLI.AgentTools.Dto;

/// <summary>Counted cards and target count for an interaction role.</summary>
internal sealed record SwapTestFloorData(
    int Count, int AimFor);
