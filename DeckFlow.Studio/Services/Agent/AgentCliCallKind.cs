namespace DeckFlow.Studio.Services.Agent;

/// <summary>Classifies CLI calls for timeout handling.</summary>
/// <remarks>
/// Read-only verbs are status, compare, and draft-run-spec. Mutating verbs are init, observe,
/// discover, import, preview, apply, reject, rollback, and finish.
/// </remarks>
internal enum AgentCliCallKind
{
    /// <summary>Commits no owner decision and may be killed at its timeout.</summary>
    /// <remarks>
    /// This classification does not guarantee absence of writes. Status uses AgentRunStore.Open,
    /// which creates and locks run.lock and deletes abandoned temporary state writes. The child
    /// needs write access to the run directory. Killing it is safe because these writes only
    /// support locking and recovery.
    /// </remarks>
    ReadOnly,

    /// <summary>May commit an owner decision and must be allowed to finish.</summary>
    Mutating
}
