namespace DeckFlow.Core.Agent;

/// <summary>Outcome of drafting an agent run specification from a deck source.</summary>
/// <param name="Spec">The drafted specification, or null when drafting failed.</param>
/// <param name="Warnings">Nonfatal diagnostics gathered while drafting.</param>
/// <param name="Error">The failure message, or null on success.</param>
public sealed record AgentRunSpecDraftResult(AgentCommandRunSpec? Spec, IReadOnlyList<string> Warnings, string? Error);
