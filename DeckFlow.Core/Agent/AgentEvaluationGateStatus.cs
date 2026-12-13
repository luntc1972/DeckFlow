namespace DeckFlow.Core.Agent;

/// <summary>Disposition of a hard requirement or validation result.</summary>
public enum AgentEvaluationGateStatus
{
    /// <summary>Evidence verifies the requirement.</summary>
    Passed,

    /// <summary>A known violation rejects the revision.</summary>
    Failed,

    /// <summary>Missing or unusable evidence blocks acceptance.</summary>
    Unknown,

    /// <summary>A non-final revision retains a violation verified under the conform rule.</summary>
    Diagnostic
}
