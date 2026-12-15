namespace DeckFlow.Core.Content;

/// <summary>A deck added directly by the creator.</summary>
public sealed record CreatorManualDeck
{
    /// <summary>Cached deck identifier.</summary>
    public required string DeckId { get; init; }

    /// <summary>Deck platform.</summary>
    public required string Platform { get; init; }

    /// <summary>URL supplied for the manual deck.</summary>
    public required string DeckUrl { get; init; }

    /// <summary>Time the deck was first added manually.</summary>
    public required DateTimeOffset AddedUtc { get; init; }
}
