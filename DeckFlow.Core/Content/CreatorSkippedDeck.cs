namespace DeckFlow.Core.Content;

/// <summary>An observation that a deck was skipped during a crawl or manual refresh.</summary>
public sealed record CreatorSkippedDeck
{
    /// <summary>Deck identifier.</summary>
    public required string DeckId { get; init; }

    /// <summary>Deck platform.</summary>
    public required string Platform { get; init; }

    /// <summary>Source account username on reads. An empty value identifies a manual deck.</summary>
    public string AccountUsername { get; init; } = string.Empty;

    /// <summary>Deck display name when known.</summary>
    public string? DeckName { get; init; }

    /// <summary>Observed deck size.</summary>
    public required int CardCount { get; init; }

    /// <summary>Reason the deck was skipped.</summary>
    public required string Reason { get; init; }

    /// <summary>Time the skip was observed.</summary>
    public required DateTimeOffset SeenUtc { get; init; }
}
