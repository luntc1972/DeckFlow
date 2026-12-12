namespace DeckFlow.Core.Agent;

/// <summary>A card dependency from a combo path and its access in the observed deck.</summary>
public sealed record AgentComboPiece
{
    /// <summary>Reported card name, if available.</summary>
    public string? Name { get; init; }

    /// <summary>Resolved canonical deck card ID, if available.</summary>
    public Guid? CardId { get; init; }

    /// <summary>Spellbook card ID, if supplied.</summary>
    public string? SourceCardId { get; init; }

    /// <summary>Scryfall Oracle ID supplied by Spellbook, distinct from a resolved deck card ID.</summary>
    public Guid? OracleId { get; init; }

    /// <summary>Required count, if supplied.</summary>
    public int? Quantity { get; init; }

    /// <summary>Access within the submitted deck, independent of execution zones.</summary>
    public AgentZone? DeckZone { get; init; }

    /// <summary>Whether Spellbook reports this piece missing.</summary>
    public bool IsMissing { get; init; }

    /// <summary>Provider zone codes for executing the path, when supplied.</summary>
    public IReadOnlyList<string>? ExecutionZones { get; init; }

    /// <summary>Provider card-state requirements, keyed by execution zone.</summary>
    public IReadOnlyDictionary<string, string>? CardStates { get; init; }

    /// <summary>Whether the provider explicitly requires this piece to be a commander.</summary>
    public bool? MustBeCommander { get; init; }
}
