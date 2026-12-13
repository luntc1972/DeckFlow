namespace DeckFlow.Studio.Models;

/// <summary>A cached or skipped deck shown in the builder's curation table.</summary>
public sealed record CreatorDeckCurationRow
{
    /// <summary>Gets the platform's deck identifier.</summary>
    public required string DeckId { get; init; }

    /// <summary>Gets the deck's display name, when available.</summary>
    public string? DeckName { get; init; }

    /// <summary>Gets the deck platform, when known.</summary>
    public string? Platform { get; init; }

    /// <summary>Gets whether the deck was added manually.</summary>
    public bool IsManual { get; init; }

    /// <summary>Gets the deck's card count.</summary>
    public int CardCount { get; init; }

    /// <summary>Gets whether the deck counts towards the profile.</summary>
    public bool IsCounted { get; init; }

    /// <summary>Gets the owner's explicit inclusion choice, when set.</summary>
    public bool? IncludedOverride { get; init; }

    /// <summary>Gets whether the deck is excluded by default.</summary>
    public bool HasAutomaticExclusion { get; init; }

    /// <summary>Gets whether an oversized observation prevents the deck from counting.</summary>
    public bool IsSkipped { get; init; }

    /// <summary>Gets the reason shown beside the inclusion choice.</summary>
    public string? Reason { get; init; }

    /// <summary>Gets the deck's measured Karsten health score.</summary>
    public double? Health { get; init; }

    /// <summary>Gets the deck's measured count of included combos.</summary>
    public double? Combos { get; init; }

    internal (string DeckId, bool? IncludedOverride) CreateSetIncludedCommand(bool included)
        // Why: Re-including a deck that counts by default only needs to clear the owner's exclusion.
        => (DeckId, included ? (HasAutomaticExclusion ? true : null) : false);
}
