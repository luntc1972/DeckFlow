namespace DeckFlow.Core.Agent;

/// <summary>The disposition of a candidate or a request without a proposed edit.</summary>
public enum AgentEvaluationDecision
{
    /// <summary>The sealed policy supports the candidate.</summary>
    Accepted,

    /// <summary>A known hard violation or sealed policy rule excludes the candidate.</summary>
    Rejected,

    /// <summary>The candidate can be recorded for exploration but cannot be accepted.</summary>
    ExplorationOnly,

    /// <summary>No edit was proposed.</summary>
    NoEdit
}
