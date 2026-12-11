namespace DeckFlow.Core.Agent;

/// <summary>Tracks the outcome of an operation whose cost has already been charged.</summary>
public enum AgentReservationStatus
{
    /// <summary>The operation has no recorded outcome yet.</summary>
    Pending = 0,

    /// <summary>The operation succeeded.</summary>
    Succeeded = 1,

    /// <summary>The operation failed.</summary>
    Failed = 2,

    /// <summary>The operation was interrupted or left incomplete.</summary>
    Abandoned = 3
}
