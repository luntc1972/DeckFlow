namespace DeckFlow.Core.Agent;

/// <summary>
/// Outcome of a candidate evaluation or decision.
/// </summary>
public enum AgentDecisionOutcome
{
    /// <summary>Required evidence unknown or incomparable.</summary>
    Unknown = 0,

    /// <summary>A hard condition blocked the decision.</summary>
    Blocked = 1,

    /// <summary>Measured goal progress after hard gates pass.</summary>
    MeasuredProgress = 2,

    /// <summary>Documented qualitative trade-off after hard gates pass.</summary>
    StrategicTradeoff = 3,

    /// <summary>Not eligible for selection.</summary>
    ExplorationOnly = 4,

    /// <summary>Goals satisfied without edits.</summary>
    AlreadySatisfied = 5,

    /// <summary>Decision accepted.</summary>
    Accepted = 6,

    /// <summary>Decision rejected.</summary>
    Rejected = 7,

    /// <summary>Budget or deadline exhausted.</summary>
    Exhausted = 8
}
