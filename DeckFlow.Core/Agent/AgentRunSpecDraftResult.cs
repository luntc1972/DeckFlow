namespace DeckFlow.Core.Agent;

/// <summary>Outcome of drafting an agent run specification from a deck source.</summary>
/// <param name="Spec">The drafted specification, or null when drafting failed.</param>
/// <param name="Warnings">Nonfatal diagnostics gathered while drafting.</param>
/// <param name="Error">The failure message, or null on success.</param>
public sealed record AgentRunSpecDraftResult(AgentCommandRunSpec? Spec, IReadOnlyList<string> Warnings, string? Error)
{
    /// <summary>The stable code for a draft validation failure.</summary>
    public string? ErrorCode { get; init; }

    /// <summary>Commander legality warnings for the drafted deck.</summary>
    public IReadOnlyList<AgentDraftLegalityWarning> LegalityWarnings { get; init; } = [];

    /// <summary>The unresolved initial-deck card names, when card resolution fails.</summary>
    public IReadOnlyList<string>? UnresolvedCards { get; init; }
}
