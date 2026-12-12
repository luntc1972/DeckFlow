namespace DeckFlow.Core.Agent;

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
