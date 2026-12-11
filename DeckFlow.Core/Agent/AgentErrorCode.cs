namespace DeckFlow.Core.Agent;

/// <summary>
/// Stable v1 contract error identifiers.
/// </summary>
public enum AgentErrorCode
{
    /// <summary>Hard criteria conflict.</summary>
    ContradictoryConstraints = 0,

    /// <summary>Hard criterion cannot be verified.</summary>
    UnsupportedHardCriterion = 1,

    /// <summary>Explicit user authority is required.</summary>
    UserAuthorizationRequired = 2,

    /// <summary>Budget limits cannot be overridden at initialization.</summary>
    BudgetOverrideForbidden = 3,

    /// <summary>Provider or data permission is not supported.</summary>
    UnsupportedProvider = 4,

    /// <summary>Goal or unit is not supported.</summary>
    UnsupportedGoal = 5,

    /// <summary>Candidate pool violates the mode contract.</summary>
    UnsupportedPool = 6,

    /// <summary>The user budget file is absent.</summary>
    MissingUserBudgetFile = 7,

    /// <summary>The user budget file has invalid limits or provenance.</summary>
    InvalidUserBudget = 8,

    /// <summary>An observation exceeded the nested provider request cap.</summary>
    NestedRequestCap = 9,

    /// <summary>The run input is missing or structurally invalid.</summary>
    InvalidRunInput = 10
}
