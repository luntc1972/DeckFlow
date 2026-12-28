namespace DeckFlow.Studio.Models.Agent;

/// <summary>What the recorded decision establishes about a proposal's outcome.</summary>
public enum AgentProposalDecisionOutcome
{
    /// <summary>The proposal was applied.</summary>
    Accepted,

    /// <summary>The recorded rationale identifies an owner rejection.</summary>
    RejectedByOwner,

    /// <summary>The decision carries a refusal code recorded by the store.</summary>
    RefusedByStore,

    /// <summary>The rejection could have been written by the owner or the store.</summary>
    RejectedUnknownOrigin
}
