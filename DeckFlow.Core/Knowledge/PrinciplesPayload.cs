namespace DeckFlow.Core.Knowledge;

/// <summary>
/// JSON payload shape for standalone principles extraction.
/// </summary>
internal sealed record PrinciplesPayload(IReadOnlyList<PrincipleItem?>? Principles = null);
