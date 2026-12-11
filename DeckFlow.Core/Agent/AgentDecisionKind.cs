namespace DeckFlow.Core.Agent;

/// <summary>
/// Durable decision types for competing proposals from one base revision.
/// </summary>
public enum AgentDecisionKind
{
    /// <summary>Candidate preview.</summary>
    Preview = 0,

    /// <summary>Evaluation recorded.</summary>
    Evaluate = 1,

    /// <summary>Select a valid evaluated candidate.</summary>
    Select = 2,

    /// <summary>Apply selected candidate.</summary>
    Apply = 3,

    /// <summary>Reject candidate.</summary>
    Reject = 4,

    /// <summary>Restore a prior revision.</summary>
    Rollback = 5,

    /// <summary>Finalize selected revision.</summary>
    Finish = 6
}
