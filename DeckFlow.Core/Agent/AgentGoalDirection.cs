namespace DeckFlow.Core.Agent;

/// <summary>
/// Direction of desired measured change.
/// </summary>
public enum AgentGoalDirection
{
    /// <summary>Higher is better.</summary>
    Increase = 0,

    /// <summary>Lower is better.</summary>
    Decrease = 1,

    /// <summary>Maintain within the sealed bounds or tolerance.</summary>
    Maintain = 2
}
