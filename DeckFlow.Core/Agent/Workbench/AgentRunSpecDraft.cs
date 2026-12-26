namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Carries a complete draft and review notes outside the run-spec JSON.</summary>
public sealed record AgentRunSpecDraft
{
    /// <summary>Gets the full in-memory run spec.</summary>
    public required AgentWorkbenchRunSpec Spec { get; init; }

    /// <summary>Gets owner review reminders as untrusted text.</summary>
    public IReadOnlyList<string> OwnerSettings { get; init; } = [];

    /// <summary>Gets envelope warnings, including fallback and omitted inputs, as untrusted text.</summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];

    /// <summary>Structured legality warnings for owner review.</summary>
    public IReadOnlyList<AgentDraftLegalityNotice> LegalityWarnings { get; init; } = [];
}
