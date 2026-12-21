namespace DeckFlow.Studio.Models.Agent;

/// <summary>Usage against one operation limit.</summary>
/// <param name="Label">The budget category name.</param>
/// <param name="Used">The number of operations used.</param>
/// <param name="Limit">The number of operations allowed.</param>
/// <param name="Remaining">The number of operations still available.</param>
/// <param name="Exhausted">Whether the operation limit has been reached.</param>
public sealed record AgentBudgetCounter(
    string Label,
    int Used,
    int Limit,
    int Remaining,
    bool Exhausted);
