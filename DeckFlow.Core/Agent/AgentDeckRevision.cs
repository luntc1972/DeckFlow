namespace DeckFlow.Core.Agent;

/// <summary>
/// Immutable deck revision and lineage; draft counts can differ from 100.
/// </summary>
public sealed record AgentDeckRevision
{
    /// <summary>Unique revision identity.</summary>
    public Guid RevisionId { get; init; }

    /// <summary>Exact base revision; null only for the initial revision.</summary>
    public Guid? BaseRevisionId { get; init; }

    /// <summary>Canonical deck content hash.</summary>
    public string DeckHash { get; init; } = string.Empty;

    /// <summary>Canonical deck snapshot.</summary>
    public IReadOnlyList<AgentCardQuantity> Entries { get; init; } = Array.Empty<AgentCardQuantity>();

    /// <summary>P0 intent revision used for this deck revision.</summary>
    public Guid IntentRevisionId { get; init; }

    /// <summary>Revision creation instant.</summary>
    public DateTimeOffset CreatedAt { get; init; }
}
