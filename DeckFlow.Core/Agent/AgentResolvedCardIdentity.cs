namespace DeckFlow.Core.Agent;

/// <summary>
/// Resolved card identity, preserving the distinction between unknown and colorless.
/// </summary>
public sealed record AgentResolvedCardIdentity
{
    /// <summary>Canonical Scryfall card identity.</summary>
    public Guid CardId { get; init; }

    /// <summary>Null for unknown identity; an empty list means known colorless.</summary>
    public IReadOnlyList<string>? ColorIdentity { get; init; }
}
