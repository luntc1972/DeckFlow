namespace DeckFlow.CLI.Agent;

internal sealed record AgentSwapTestInput(IReadOnlyList<AgentSwapTestVariant?>? Variants);

internal sealed record AgentSwapTestVariant(IReadOnlyList<AgentSwapTestPair?>? Swaps);

internal sealed record AgentSwapTestPair(string? Out, string? In);
