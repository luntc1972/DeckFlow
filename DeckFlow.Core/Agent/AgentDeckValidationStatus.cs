namespace DeckFlow.Core.Agent;

/// <summary>Outcome of validating a Commander deck against known rules and sealed constraints.</summary>
public enum AgentDeckValidationStatus
{
    /// <summary>All checked rules and constraints passed.</summary>
    Pass,

    /// <summary>At least one known rule or constraint failed, with no unresolved evidence.</summary>
    Fail,

    /// <summary>Required evidence was unavailable, preventing a verified pass.</summary>
    BlockedUnknown
}
