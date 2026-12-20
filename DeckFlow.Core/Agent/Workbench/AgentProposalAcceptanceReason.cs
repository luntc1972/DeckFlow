namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Explains the Workbench acceptance hint.</summary>
public enum AgentProposalAcceptanceReason
{
    /// <summary>The preview can be offered for acceptance.</summary>
    Accepted,

    /// <summary>The preview base is no longer current.</summary>
    StaleBase,

    /// <summary>An evaluation gate failed.</summary>
    FailedGate,

    /// <summary>An evaluation gate could not be verified.</summary>
    UnknownGate,

    /// <summary>A goal could not be verified.</summary>
    UnknownGoal,

    /// <summary>The evaluation decision was not Accepted.</summary>
    DecisionNotAccepted
}
