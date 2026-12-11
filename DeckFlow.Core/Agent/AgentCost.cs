namespace DeckFlow.Core.Agent;

/// <summary>
/// Accounting units charged by an operation.
/// </summary>
public sealed record AgentCost
{
    /// <summary>Observation units.</summary>
    public int Observations { get; init; }

    /// <summary>Proposal units.</summary>
    public int Proposals { get; init; }

    /// <summary>Accepted revision units.</summary>
    public int AcceptedRevisions { get; init; }
}
