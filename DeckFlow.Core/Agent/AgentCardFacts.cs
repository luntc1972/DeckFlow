using System.Text.Json.Serialization;

namespace DeckFlow.Core.Agent;

/// <summary>Canonical Scryfall facts. Null fields indicate that the source did not provide the fact.</summary>
public sealed record AgentCardFacts
{
    /// <summary>Canonical Scryfall card ID, including for cards with multiple faces.</summary>
    public required Guid CardId { get; init; }

    /// <summary>Canonical card name.</summary>
    public required string Name { get; init; }

    /// <summary>The Scryfall oracle identity for local role assignment.</summary>
    [JsonIgnore]
    public string? OracleId { get; init; }

    /// <summary>Printed mana symbols in Scryfall notation, including an empty string for no cost.</summary>
    public string? ManaCost { get; init; }

    /// <summary>Scryfall layout, when supplied.</summary>
    public string? Layout { get; init; }

    /// <summary>Scryfall mana production symbols. Null indicates that the field was absent.</summary>
    public IReadOnlyList<string>? ProducedMana { get; init; }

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
