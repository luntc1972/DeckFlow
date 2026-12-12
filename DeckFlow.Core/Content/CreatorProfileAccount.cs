namespace DeckFlow.Core.Content;

/// <summary>An upstream account associated with a deck builder.</summary>
public sealed record CreatorProfileAccount
{
    /// <summary>The associated builder's slug.</summary>
    public required string Slug { get; init; }

    /// <summary>The account's deck-hosting platform.</summary>
    public required string Platform { get; init; }

    /// <summary>The username sent to the deck-hosting platform.</summary>
    public required string Username { get; init; }

    /// <summary>The upstream profile URL, when known.</summary>
    public string? ProfileUrl { get; init; }

    /// <summary>When this account was last successfully crawled, if ever.</summary>
    public DateTimeOffset? LastCrawledUtc { get; init; }

    /// <summary>When this account was added to the builder.</summary>
    public required DateTimeOffset AddedUtc { get; init; }

    /// <summary>Whether this account matches the builder's primary identity.</summary>
    public bool IsPrimary { get; init; }
}
