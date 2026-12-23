namespace DeckFlow.Core.Agent;

/// <summary>The allowlisted objective and current revision of an agent run.</summary>
/// <param name="RunId">Identifier of the run.</param>
/// <param name="RevisionId">Identifier of the current deck revision.</param>
/// <param name="DeckHash">Hash of the current deck revision.</param>
/// <param name="IntentRevisionId">Intent revision associated with the current deck revision.</param>
/// <param name="Mode">Sealed run mode.</param>
/// <param name="Format">Sealed deck format.</param>
/// <param name="Commanders">Sealed commander slots.</param>
/// <param name="InitialStrategy">Bounded, untrusted owner-supplied strategy.</param>
/// <param name="Goals">Goals in sealed order.</param>
/// <param name="Constraints">Sealed deck constraints.</param>
/// <param name="CardIntents">Sealed card intents.</param>
/// <param name="Pool">Sealed pool and current quantities.</param>
/// <param name="CandidateBoards">Optional candidate boards in sealed order.</param>
/// <param name="Permissions">Allowlisted knowledge permissions.</param>
/// <param name="BatchLimits">Sealed additions and removals per change set.</param>
/// <param name="Settings">Allowlisted settings.</param>
/// <param name="Capabilities">Capabilities indicated by sealed settings.</param>
public sealed record AgentRunContext(
    Guid RunId,
    Guid RevisionId,
    string DeckHash,
    Guid IntentRevisionId,
    AgentMode Mode,
    string Format,
    IReadOnlyList<AgentContextCommander> Commanders,
    AgentUntrustedText? InitialStrategy,
    IReadOnlyList<AgentContextGoal> Goals,
    AgentContextConstraints Constraints,
    IReadOnlyList<AgentContextCardIntent> CardIntents,
    AgentContextPool Pool,
    IReadOnlyList<AgentContextCandidateBoard>? CandidateBoards,
    AgentContextPermissions Permissions,
    AgentBatchLimits BatchLimits,
    AgentContextSettings Settings,
    AgentContextCapabilities Capabilities)
{
    /// <summary>Version of the context payload schema.</summary>
    public required int ContextSchemaVersion { get; init; }
}
