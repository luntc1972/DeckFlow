namespace DeckFlow.Core.Agent;

/// <summary>A candidate board with its cards in the order supplied by the run spec.</summary>
public sealed record AgentCandidateBoard
{
    /// <summary>The source board kind.</summary>
    public required AgentCandidateBoardKind Kind { get; init; }

    /// <summary>The ordered canonical card IDs in the board.</summary>
    public required IReadOnlyList<Guid> CardIds { get; init; }
}
