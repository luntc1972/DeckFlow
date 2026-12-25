namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Classifies the result of a Workbench call.</summary>
/// <remarks>
/// For <c>agent</c> commands (AgentCommandExitCodes), exit 0 maps to Succeeded, 2 to MalformedInput,
/// 5 to Exhausted (BudgetExhausted or DeadlineExpired), and 6 to ExecutionFailure. For exit 4, map
/// StaleRevision to Stale, ObservationCancelled to Cancelled, ObservationTimedOut to TimedOut,
/// and every other error to Rejected. The envelope strings MalformedInput and ExecutionFailure
/// leave ErrorCode null because they are outside AgentErrorCode.
/// <para>
/// For <c>tool draft-run-spec</c> (AgentToolEnvelope and AgentToolExitCodes), Ok maps to Succeeded,
/// <c>input</c> to MalformedInput, <c>knowledge-unavailable</c>, <c>unresolved-cards</c>, or
/// <c>invalid-deck</c> to Rejected, and <c>tool-error</c> or
/// <c>serialization</c> to ExecutionFailure. Any other unsuccessful tool exit, including an
/// unrecognized error string or a usage failure with no envelope, maps to ExecutionFailure.
/// ErrorCode is set for <c>unresolved-cards</c> and <c>invalid-deck</c>, and stays null for other tool-domain strings.
/// </para>
/// </remarks>
public enum AgentWorkbenchOutcome
{
    /// <summary>The operation completed successfully.</summary>
    Succeeded,

    /// <summary>The input failed validation.</summary>
    MalformedInput,

    /// <summary>The operation was refused.</summary>
    Rejected,

    /// <summary>The budget or deadline was exhausted.</summary>
    Exhausted,

    /// <summary>The operation failed to execute.</summary>
    ExecutionFailure,

    /// <summary>The operation was based on a stale revision.</summary>
    Stale,

    /// <summary>The observation was cancelled.</summary>
    Cancelled,

    /// <summary>The observation timed out.</summary>
    TimedOut,

    /// <summary>No adapter or connection is available.</summary>
    NotConnected
}
