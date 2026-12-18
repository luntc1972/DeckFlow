namespace DeckFlow.Web.Services.Edhrec;

/// <summary>A card entry and its metrics from one list on an EDHREC commander page.</summary>
public sealed record EdhrecCommanderCardListEntry
{
    /// <summary>Gets the card's EDHREC display name.</summary>
    public required string CardName { get; init; }

    /// <summary>Gets the header of the list containing the card.</summary>
    public required string ListHeader { get; init; }

    /// <summary>Gets the number of decks playing the card, when present.</summary>
    public int? Decks { get; init; }

    /// <summary>Gets the number of potential decks, when present.</summary>
    public int? PotentialDecks { get; init; }

    /// <summary>Gets the lift reported by EDHREC, when present.</summary>
    public double? Lift { get; init; }

    /// <summary>Gets the synergy reported by EDHREC, when present.</summary>
    public double? Synergy { get; init; }
}
