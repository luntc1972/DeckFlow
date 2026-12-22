namespace DeckFlow.Studio.Services.Agent;

/// <summary>Describes what the caller learned about a CLI invocation.</summary>
internal enum AgentCliCompletion
{
    /// <summary>The process exited and its output was collected.</summary>
    Exited,

    /// <summary>The read-only call reached its deadline.</summary>
    TimedOut,

    /// <summary>The mutating call continues after the notice interval.</summary>
    StillRunning,

    /// <summary>A matching mutation already holds the reservation.</summary>
    AlreadyRunning,

    /// <summary>Studio could not start the CLI.</summary>
    FailedToStart
}
