namespace DeckFlow.Core.Integration;

/// <summary>
/// Counts of eligible Spellbook variants and returned results for each list.
/// Variants whose eligibility cannot be determined beyond a cap are included in the total.
/// </summary>
public sealed record SpellbookResultTruncation
{
    /// <summary>Included results before the cap, or null when the source list is unknown.</summary>
    public int? IncludedTotal { get; init; }

    /// <summary>Included results returned after the cap.</summary>
    public int IncludedReturned { get; init; }

    /// <summary>Whether included results were capped, or null when the total is unknown.</summary>
    public bool? IncludedTruncated => IncludedTotal is { } total ? total > IncludedReturned : null;

    /// <summary>Almost-included results before the cap, or null when the source list is unknown.</summary>
    public int? AlmostTotal { get; init; }

    /// <summary>Almost-included results returned after the cap.</summary>
    public int AlmostReturned { get; init; }

    /// <summary>Whether almost-included results were capped, or null when the total is unknown.</summary>
    public bool? AlmostTruncated => AlmostTotal is { } total ? total > AlmostReturned : null;
}
