namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Identifies the CLI exhaustion gate for an operation.</summary>
public enum AgentWorkbenchExhaustionGate
{
    /// <summary>Never blocks on exhaustion.</summary>
    None,

    /// <summary>Blocks when the deadline passes.</summary>
    DeadlineOnly,

    /// <summary>Blocks on deadline or Proposal exhaustion.</summary>
    Proposals,

    /// <summary>Blocks on deadline or AcceptedRevision exhaustion.</summary>
    AcceptedRevisions,

    /// <summary>Blocks on deadline or exhaustion of any counter.</summary>
    AnyCounter
}
