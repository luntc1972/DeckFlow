namespace DeckFlow.Core.Agent;

/// <summary>One input position in a card-facts observation.</summary>
public sealed record AgentCardFactEvidence
{
    /// <summary>Session canonical ID, or null when the name was unresolved.</summary>
    public Guid? CanonicalId { get; init; }

    /// <summary>Facts from a matching response card, or null if identity could not be verified.</summary>
    public AgentCardFacts? Facts { get; init; }

    /// <summary>Rulings when requested and available.</summary>
    public AgentCardRulings? Rulings { get; init; }

    /// <summary>Whether the verified response supplied all required facts.</summary>
    public AgentEvidenceCompleteness Completeness { get; init; }

    /// <summary>Fingerprint of the original normalized provider response for this card.</summary>
    public AgentSourceFingerprint? Fingerprint { get; init; }

    /// <summary>Original observation ID when the card was served from cached evidence.</summary>
    public Guid? ReusedEvidenceId { get; init; }
}
