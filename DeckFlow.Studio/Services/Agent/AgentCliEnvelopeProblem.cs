namespace DeckFlow.Studio.Services.Agent;

/// <summary>Identifies why the CLI reply could not be accepted.</summary>
internal enum AgentCliEnvelopeProblem
{
    /// <summary>The reply was accepted.</summary>
    None,

    /// <summary>The CLI did not write a reply.</summary>
    NoOutput,

    /// <summary>The output was not an unambiguous JSON object.</summary>
    NotJson,

    /// <summary>The captured output was incomplete.</summary>
    Truncated,

    /// <summary>The reply did not specify a schema version.</summary>
    MissingSchemaVersion,

    /// <summary>The reply specified an unsupported schema version.</summary>
    UnsupportedSchemaVersion,

    /// <summary>The command or tool echo did not match the invocation.</summary>
    WrongCommand,

    /// <summary>The run identifier echo did not match the invocation.</summary>
    WrongRunId,

    /// <summary>The command returned usage instructions.</summary>
    UsageResponse,

    /// <summary>The invocation reached its deadline.</summary>
    TimedOut,

    /// <summary>The invocation was still running when the caller resumed.</summary>
    StillRunning,

    /// <summary>A matching invocation was already running.</summary>
    AlreadyRunning,

    /// <summary>The CLI did not start.</summary>
    FailedToStart
}
