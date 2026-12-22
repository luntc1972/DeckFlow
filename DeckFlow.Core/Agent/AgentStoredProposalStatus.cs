namespace DeckFlow.Core.Agent;

/// <summary>Describes the current disposition of a stored proposal.</summary>
public enum AgentStoredProposalStatus
{
    /// <summary>The proposal can still be decided on the current revision.</summary>
    Pending,

    /// <summary>The proposal's candidate revision was applied.</summary>
    Applied,

    /// <summary>The proposal's candidate revision was rejected.</summary>
    Rejected,

    /// <summary>The proposal has no decision and its base or run is no longer active.</summary>
    Superseded
}
