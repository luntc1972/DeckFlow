namespace DeckFlow.Core.Agent;

/// <summary>
/// P0 card intent; required user-confirmed roles are sealed.
/// </summary>
public sealed record AgentCardIntent
{
    /// <summary>Canonical card ID.</summary>
    public Guid CardId { get; init; }

    /// <summary>One or more intended roles.</summary>
    public IReadOnlyList<string> Roles { get; init; } = Array.Empty<string>();

    /// <summary>Intended zone, if known.</summary>
    public AgentZone? IntendedZone { get; init; }

    /// <summary>Intended use, as data.</summary>
    public string? IntendedUse { get; init; }

    /// <summary>Intended casting behavior.</summary>
    public AgentCastIntent CastIntent { get; init; }

    /// <summary>User-confirmed versus inferred intent.</summary>
    public AgentAuthority Authority { get; init; }

    /// <summary>Whether user-confirmed intent is required.</summary>
    public bool Required { get; init; }

    /// <summary>Optional confidence of inferred intent.</summary>
    public decimal? Confidence { get; init; }

    /// <summary>Supporting evidence identifiers.</summary>
    public IReadOnlyList<Guid> EvidenceIds { get; init; } = Array.Empty<Guid>();
}
