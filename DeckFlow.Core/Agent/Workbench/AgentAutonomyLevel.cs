namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Identifies a Workbench autonomy level.</summary>
public enum AgentAutonomyLevel
{
    /// <summary>Advisory assistance.</summary>
    Advisory,

    /// <summary>Assistance requiring approval.</summary>
    ApprovalRequired,

    /// <summary>Supervised optimization.</summary>
    SupervisedOptimization
}
