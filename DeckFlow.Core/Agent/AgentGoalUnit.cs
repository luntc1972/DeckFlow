namespace DeckFlow.Core.Agent;

/// <summary>
/// Units of a measured criterion.
/// </summary>
public enum AgentGoalUnit
{
    /// <summary>Qualitative or boolean criterion.</summary>
    None = 0,

    /// <summary>Number of cards or slots.</summary>
    Count = 1,

    /// <summary>Percentage points, not relative percentage change.</summary>
    PercentagePoints = 2
}
