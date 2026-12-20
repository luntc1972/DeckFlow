namespace DeckFlow.CLI.Agent;

/// <summary>A card suggested by a sealed board or EDHREC.</summary>
public sealed record ObservedCandidate
{
    /// <summary>The display name from the source.</summary>
    public required string CardName { get; init; }

    /// <summary>The canonical ID for a board card or resolved EDHREC card, or null when unresolved.</summary>
    public Guid? CanonicalCardId { get; init; }

    /// <summary>The one-based position in the source.</summary>
    public required int Rank { get; init; }

    /// <summary>Whether the card is in the run's authorized pool.</summary>
    public required bool InPool { get; init; }

    /// <summary>Whether EDHREC listed the card under New Cards.</summary>
    public bool IsNew { get; init; }

    /// <summary>The EDHREC list header of the selected entry, when applicable.</summary>
    public string? ListHeader { get; init; }

    /// <summary>The number of decks playing the card, when reported by EDHREC.</summary>
    public int? Decks { get; init; }

    /// <summary>The number of potential decks, when reported by EDHREC.</summary>
    public int? PotentialDecks { get; init; }

    /// <summary>The lift reported by EDHREC, when available.</summary>
    public double? Lift { get; init; }

    /// <summary>The synergy reported by EDHREC, when available.</summary>
    public double? Synergy { get; init; }
}
