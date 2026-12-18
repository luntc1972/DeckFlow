namespace DeckFlow.Core.Agent;

/// <summary>
/// The schema v1 per-operation cost table. Accounting and reservations belong to the session state layer.
/// </summary>
public static class AgentCostTable
{
    /// <summary>Maximum nested provider requests per observation call, including retries.</summary>
    public const int MaxNestedRequests = 4;

    /// <summary>Maximum nested provider requests per deck-tool observation call, including retries.</summary>
    public const int MaxDeckToolNestedRequests = 8;

    /// <summary>Maximum card IDs in a single Scryfall collection request.</summary>
    public const int MaxScryfallCollectionIds = 75;

    /// <summary>Maximum total number of card IDs across a run's candidate boards.</summary>
    public const int MaxCandidateBoardCards = 250;

    /// <summary>Returns the cost of one operation; cache hits and failures still cost an observation.</summary>
    public static AgentCost For(AgentOperation operation) => operation switch
    {
        AgentOperation.Observe => new AgentCost { Observations = 1 },
        AgentOperation.Preview => new AgentCost { Proposals = 1 },
        AgentOperation.Apply => new AgentCost { AcceptedRevisions = 1 },
        AgentOperation.Status or AgentOperation.Reject or AgentOperation.Rollback or AgentOperation.Finish => new AgentCost(),
        _ => throw new ArgumentOutOfRangeException(nameof(operation))
    };

    /// <summary>Checks the nested request count without refunding the observation charge on failure.</summary>
    public static AgentCostResult Observation(int nestedRequests) => new()
    {
        Cost = For(AgentOperation.Observe),
        Error = nestedRequests < 0 || nestedRequests > MaxNestedRequests ? AgentErrorCode.NestedRequestCap : null
    };

    /// <summary>Checks the deck-tool nested request count without refunding the observation charge on failure.</summary>
    public static AgentCostResult DeckToolObservation(int nestedRequests) => new()
    {
        Cost = For(AgentOperation.Observe),
        Error = nestedRequests < 0 || nestedRequests > MaxDeckToolNestedRequests ? AgentErrorCode.NestedRequestCap : null
    };
}
