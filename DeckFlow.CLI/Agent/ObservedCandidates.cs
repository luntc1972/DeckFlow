namespace DeckFlow.CLI.Agent;

/// <summary>Candidate sources for an observed deck revision.</summary>
public sealed record ObservedCandidates
{
    /// <summary>The sealed boards in order, followed by EDHREC.</summary>
    public required IReadOnlyList<ObservedCandidateSource> Sources { get; init; }

    /// <summary>The validation limits of the observation.</summary>
    public required string Note { get; init; }
}
