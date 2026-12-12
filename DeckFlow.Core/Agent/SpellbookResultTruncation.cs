namespace DeckFlow.Core.Agent;

/// <summary>Counts of eligible, parsed Spellbook results before and after the per-list caps.</summary>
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
