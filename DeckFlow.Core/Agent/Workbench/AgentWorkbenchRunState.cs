namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Represents the envelope status state. Use the operation catalog for availability.</summary>
public enum AgentWorkbenchRunState
{
    /// <summary>The envelope reports an active run.</summary>
    Active,

    /// <summary>The run has been finalized.</summary>
    Finalized,

    /// <summary>Both Proposals and AcceptedRevisions are spent.</summary>
    BudgetExhausted,

    /// <summary>The run deadline has passed.</summary>
    DeadlineExpired
}
