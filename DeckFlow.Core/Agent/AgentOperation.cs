namespace DeckFlow.Core.Agent;

/// <summary>
/// Session operations for the v1 cost table.
/// </summary>
public enum AgentOperation
{
    /// <summary>Observation, including discovery and facts.</summary>
    Observe = 0,

    /// <summary>Preview or validation of a change set.</summary>
    Preview = 1,

    /// <summary>Accept a revision.</summary>
    Apply = 2,

    /// <summary>Read session status.</summary>
    Status = 3,

    /// <summary>Reject a preview.</summary>
    Reject = 4,

    /// <summary>Restore a prior revision, without refund.</summary>
    Rollback = 5,

    /// <summary>Finalize using stored evidence and local checks.</summary>
    Finish = 6
}
