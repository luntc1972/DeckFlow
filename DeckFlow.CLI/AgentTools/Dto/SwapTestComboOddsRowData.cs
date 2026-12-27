namespace DeckFlow.CLI.AgentTools.Dto;

internal sealed record SwapTestComboOddsRowData(int CardsSeen, double CurrentPercent, double VariantPercent,
    double CurrentPercentWithTutors, double VariantPercentWithTutors);
