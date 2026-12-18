namespace DeckFlow.CLI.Agent;

/// <summary>A sealed candidate board or EDHREC page and its ranked candidates.</summary>
public sealed record ObservedCandidateSource
{
    /// <summary>The sealed board kind or Edhrec.</summary>
    public required string Kind { get; init; }

    /// <summary>The one-based position of this source in the observation.</summary>
    public required int Rank { get; init; }

    /// <summary>The source outcome: Ok, Empty, NotAuthorized, or Unavailable.</summary>
    public required string Status { get; init; }

    /// <summary>A short description of the source outcome.</summary>
    public required string Note { get; init; }

    /// <summary>The EDHREC bracket slug or unfiltered when a page was used.</summary>
    public string? Page { get; init; }

    /// <summary>Why EDHREC fell back to the unfiltered page, when applicable.</summary>
    public string? FallbackReason { get; init; }

    /// <summary>The candidates in source rank order.</summary>
    public required IReadOnlyList<ObservedCandidate> Candidates { get; init; }
}
