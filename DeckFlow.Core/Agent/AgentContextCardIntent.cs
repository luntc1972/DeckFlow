namespace DeckFlow.Core.Agent;

/// <summary>A sealed intent for a card.</summary>
/// <param name="CardId">Card identifier.</param>
/// <param name="Name">Stored catalog name, if available.</param>
/// <param name="CastIntent">Sealed cast intent.</param>
/// <param name="Required">Whether the intent is required.</param>
/// <param name="Roles">Bounded, untrusted roles in sealed order.</param>
/// <param name="IntendedZone">Intended zone, if supplied.</param>
/// <param name="IntendedUse">Bounded, untrusted owner text describing the intended use, if supplied.</param>
/// <param name="Authority">Authority of the intent.</param>
/// <param name="Confidence">Confidence of the intent, if supplied.</param>
public sealed record AgentContextCardIntent(
    Guid CardId,
    string? Name,
    AgentCastIntent CastIntent,
    bool Required,
    IReadOnlyList<AgentUntrustedText?> Roles,
    AgentZone? IntendedZone,
    AgentUntrustedText? IntendedUse,
    AgentAuthority Authority,
    decimal? Confidence)
{
    /// <summary>Gets the labelled owner-supplied name when verification is missing.</summary>
    public AgentUntrustedText? NameText { get; init; }
}
