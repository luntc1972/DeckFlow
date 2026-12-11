namespace DeckFlow.Core.Agent;

/// <summary>
/// Cost and optional failure; failed observations remain charged.
/// </summary>
public sealed record AgentCostResult
{
    /// <summary>Cost charged regardless of observation result.</summary>
    public AgentCost Cost { get; init; } = new();

    /// <summary>Failure code, if the operation exceeds a bound.</summary>
    public AgentErrorCode? Error { get; init; }
}
