namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Identifies the budget counter charged by an operation.</summary>
public enum AgentWorkbenchChargedCounter
{
    /// <summary>No budget counter.</summary>
    None,

    /// <summary>One Observation.</summary>
    Observation,

    /// <summary>One Proposal.</summary>
    Proposal,

    /// <summary>One AcceptedRevision.</summary>
    AcceptedRevision
}
