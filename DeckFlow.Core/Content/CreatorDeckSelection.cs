namespace DeckFlow.Core.Content;

/// <summary>An owner override and the latest automatic exclusion reason for a cached deck.</summary>
public sealed record CreatorDeckSelection
{
    /// <summary>Cached deck identifier.</summary>
    public required string DeckId { get; init; }

    /// <summary>Deck platform, or null for an unclaimed legacy row.</summary>
    public string? Platform { get; init; }

    /// <summary>Owner inclusion choice, or null to use the automatic rule.</summary>
    public bool? IncludedOverride { get; init; }

    /// <summary>Current automatic exclusion reason, when present.</summary>
    public string? AutoExclusionReason { get; init; }

    /// <summary>Time the selection was last updated.</summary>
    public required DateTimeOffset UpdatedUtc { get; init; }

    internal static bool IsDeckCounted(bool isSkipped, CreatorDeckSelection? selection)
        => !isSkipped && (selection?.IncludedOverride ?? (selection?.AutoExclusionReason is null));
}
