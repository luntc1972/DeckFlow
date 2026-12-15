namespace DeckFlow.Core.Content;

/// <summary>A deck builder and the accounts associated with it.</summary>
public sealed record CreatorProfileBuilderSummary
{
    /// <summary>The builder's slug.</summary>
    public required string Slug { get; init; }

    /// <summary>The builder's optional display name.</summary>
    public string? DisplayName { get; init; }

    /// <summary>The builder's accounts with the primary account first.</summary>
    public required IReadOnlyList<CreatorProfileAccount> Accounts { get; init; }

    /// <summary>The latest crawl time across the builder's accounts, if any.</summary>
    public DateTimeOffset? LastCrawledUtc { get; init; }

    /// <summary>When the builder's source settings were last updated.</summary>
    public required DateTimeOffset UpdatedUtc { get; init; }
}
