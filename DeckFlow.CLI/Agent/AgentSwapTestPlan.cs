using DeckFlow.Web.Services.Goldfish;

namespace DeckFlow.CLI.Agent;

internal sealed record AgentSwapTestPlan(
    IReadOnlyList<IReadOnlyList<CardSwap>> Variants,
    IReadOnlyList<string> Keep,
    int Bracket,
    bool BracketDefaulted);
