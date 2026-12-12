using DeckFlow.Core.Agent;

namespace DeckFlow.CLI.Agent;

/// <summary>Local validation of imported names against canonical card identities.</summary>
public sealed record AgentImportNameCheck
{
    /// <summary>Whether every name resolved, or an unresolved name blocks use of the import.</summary>
    public required AgentEvidenceStatus Status { get; init; }

    /// <summary>Stable error when a name did not resolve.</summary>
    public AgentErrorCode? Error { get; init; }

    /// <summary>Diagnostic without user-supplied text.</summary>
    public string? Diagnostic { get; init; }
}
