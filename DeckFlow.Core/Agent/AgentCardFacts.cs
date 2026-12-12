namespace DeckFlow.Core.Agent;

/// <summary>Canonical Scryfall facts. Null fields indicate that the source did not provide the fact.</summary>
public sealed record AgentCardFacts
{
    /// <summary>Canonical Scryfall card ID, including for cards with multiple faces.</summary>
    public required Guid CardId { get; init; }

    /// <summary>Canonical card name.</summary>
    public required string Name { get; init; }

    /// <summary>Printed mana symbols in Scryfall notation, including an empty string for no cost.</summary>
    public string? ManaCost { get; init; }

    /// <summary>Type line of the card.</summary>
    public string? TypeLine { get; init; }

    /// <summary>Card-level Oracle text. Some layouts provide Oracle text only on their faces.</summary>
    public string? OracleText { get; init; }

    /// <summary>Scryfall keyword labels.</summary>
    public IReadOnlyList<string>? Keywords { get; init; }

    /// <summary>Card colors, with an empty list for known colorless cards.</summary>
    public IReadOnlyList<string>? Colors { get; init; }

    /// <summary>Commander color identity, with an empty list for known colorless identity.</summary>
    public IReadOnlyList<string>? ColorIdentity { get; init; }

    /// <summary>Scryfall legality by format, including the original status for each format.</summary>
    public IReadOnlyDictionary<string, string>? Legalities { get; init; }

    /// <summary>Ordered face facts. Null indicates that an expected face collection is missing.</summary>
    public IReadOnlyList<AgentCardFaceFacts>? Faces { get; init; }

    /// <summary>Verbatim Oracle lines indicating possible alternative costs or free casting.</summary>
    public IReadOnlyList<string> AlternateCostEvidence { get; init; } = [];

    /// <summary>Whether card or face Oracle text was truncated.</summary>
    public bool Truncated { get; init; }
}

/// <summary>Facts for one face of a canonical card.</summary>
public sealed record AgentCardFaceFacts
{
    /// <summary>Name of the face.</summary>
    public required string Name { get; init; }

    /// <summary>Face mana cost in Scryfall notation.</summary>
    public string? ManaCost { get; init; }

    /// <summary>Face type line.</summary>
    public string? TypeLine { get; init; }

    /// <summary>Face Oracle text.</summary>
    public string? OracleText { get; init; }

    /// <summary>Face colors, with an empty list for known colorless faces.</summary>
    public IReadOnlyList<string>? Colors { get; init; }

    /// <summary>Verbatim Oracle lines indicating possible alternative costs or free casting.</summary>
    public IReadOnlyList<string> AlternateCostEvidence { get; init; } = [];
}

/// <summary>A dated Scryfall ruling.</summary>
public sealed record AgentCardRuling
{
    /// <summary>Publication date as reported by Scryfall.</summary>
    public string? PublishedAt { get; init; }

    /// <summary>Ruling source as reported by Scryfall.</summary>
    public string? Source { get; init; }

    /// <summary>Ruling comment, or null if omitted by the provider.</summary>
    public string? Comment { get; init; }
}

/// <summary>Available rulings for a canonical card, including a known empty list.</summary>
public sealed record AgentCardRulings
{
    /// <summary>Rulings in provider order.</summary>
    public IReadOnlyList<AgentCardRuling> Items { get; init; } = [];

    /// <summary>Whether the ruling count or any ruling comment was truncated.</summary>
    public bool Truncated { get; init; }
}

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
