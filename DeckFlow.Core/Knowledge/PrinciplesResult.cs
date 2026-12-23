namespace DeckFlow.Core.Knowledge;

/// <summary>
/// Extracted principles and instructions with per-call token usage.
/// </summary>
public sealed record PrinciplesResult(IReadOnlyList<PrincipleItem> Principles, TokenUsage Usage);
