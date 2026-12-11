namespace DeckFlow.Core.Agent;

/// <summary>
/// Distinct evidence outcomes; empty success is not failure.
/// </summary>
public enum AgentEvidenceStatus
{
    /// <summary>Successful evidence.</summary>
    Available = 0,

    /// <summary>Unsupported request.</summary>
    Unsupported = 1,

    /// <summary>Successful empty result.</summary>
    NoData = 2,

    /// <summary>Source could not provide evidence.</summary>
    Unavailable = 3,

    /// <summary>Incomplete or truncated evidence.</summary>
    Partial = 4,

    /// <summary>Budget or deadline prevented completion.</summary>
    BudgetExpired = 5,

    /// <summary>Evidence is no longer fresh.</summary>
    Stale = 6,

    /// <summary>A prerequisite or permission blocked the request.</summary>
    Blocked = 7
}
