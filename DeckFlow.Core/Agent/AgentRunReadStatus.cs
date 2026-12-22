namespace DeckFlow.Core.Agent;

/// <summary>Describes the result of reading the agent run store.</summary>
public enum AgentRunReadStatus
{
    /// <summary>The read succeeded.</summary>
    Ok,

    /// <summary>The requested run was absent.</summary>
    NotFound,

    /// <summary>The store could not be read.</summary>
    Unreadable,

    /// <summary>The stored format is unsupported.</summary>
    UnsupportedFormat,

    /// <summary>The configured run root failed validation.</summary>
    RunRootRejected,
}
