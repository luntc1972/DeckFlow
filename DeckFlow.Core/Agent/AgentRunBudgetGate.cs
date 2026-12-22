namespace DeckFlow.Core.Agent;

/// <summary>Specifies which charged counters can block an operation before the deadline.</summary>
public enum AgentRunBudgetGate
{
    /// <summary>Blocks when any counter is spent.</summary>
    AnyCounter,

    /// <summary>Checks the deadline without checking counters.</summary>
    Preview,

    /// <summary>Blocks when the proposal counter is spent.</summary>
    Import,

    /// <summary>Blocks when the accepted revision counter is spent.</summary>
    Apply,

    /// <summary>Reports exhaustion when both proposal and accepted revision counters are spent.</summary>
    Status
}
