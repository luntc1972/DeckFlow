namespace DeckFlow.Web.Services.Edhrec;

/// <summary>The result of looking up a commander's EDHREC card lists.</summary>
public sealed record EdhrecCommanderCardListResult
{
    /// <summary>Gets whether an EDHREC page was fetched and parsed.</summary>
    public bool Succeeded { get; init; }

    /// <summary>Gets the bracket slug or <c>unfiltered</c> for a successful fetch.</summary>
    public string? Page { get; init; }

    /// <summary>Gets the entries in page order, including repeats across lists.</summary>
    public IReadOnlyList<EdhrecCommanderCardListEntry> Entries { get; init; } = [];

    /// <summary>Gets why the result came from the unfiltered page when a bracket applied.</summary>
    public string? FallbackReason { get; init; }

    /// <summary>Gets why the source is unavailable when it can report a specific reason.</summary>
    public string? UnavailableReason { get; init; }
}
