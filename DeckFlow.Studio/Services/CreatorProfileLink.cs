namespace DeckFlow.Studio.Services;

/// <summary>Saved source and measurement state for one canonical creator slug.</summary>
public sealed record CreatorProfileLink
{
    /// <summary>Gets the saved deck platform, if any.</summary>
    public string? Platform { get; init; }

    /// <summary>Gets whether a saved deck source exists.</summary>
    public bool HasSavedSource => Platform is not null;

    /// <summary>Gets the saved platform username, if any.</summary>
    public string? Username { get; init; }

    /// <summary>Gets the last source crawl time, if any.</summary>
    public DateTimeOffset? LastCrawledUtc { get; init; }

    /// <summary>Gets the last measurement time, if any.</summary>
    public DateTimeOffset? MeasuredUtc { get; init; }

    /// <summary>Gets whether the measured sample was insufficient.</summary>
    public bool InsufficientSample { get; init; }
}
