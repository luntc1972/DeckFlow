namespace DeckFlow.Core.Integration;

/// <summary>A card dependency reported by a Commander Spellbook variant.</summary>
public sealed record SpellbookComboPiece
{
    /// <summary>Reported card name, if available.</summary>
    public string? Name { get; init; }

    /// <summary>Spellbook card ID, if supplied.</summary>
    public string? SourceCardId { get; init; }

    /// <summary>Scryfall Oracle ID supplied by Spellbook.</summary>
    public Guid? OracleId { get; init; }

    /// <summary>Required count, if supplied.</summary>
    public int? Quantity { get; init; }

    /// <summary>Provider zone codes for executing the combo, when supplied.</summary>
    public IReadOnlyList<string>? ExecutionZones { get; init; }

    /// <summary>Provider card-state requirements, keyed by execution zone.</summary>
    public IReadOnlyDictionary<string, string>? CardStates { get; init; }

    /// <summary>Whether the provider explicitly requires this piece to be a commander.</summary>
    public bool? MustBeCommander { get; init; }
}
