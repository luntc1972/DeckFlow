namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Identifies a Workbench operation.</summary>
public enum AgentWorkbenchOperation
{
    /// <summary>The <c>tool draft-run-spec</c> operation.</summary>
    DraftRunSpec,

    /// <summary>The <c>agent init</c> operation.</summary>
    Initialize,

    /// <summary>The <c>agent status</c> operation.</summary>
    Status,

    /// <summary>The <c>agent observe</c> operation.</summary>
    Observe,

    /// <summary>The <c>agent discover</c> operation.</summary>
    Discover,

    /// <summary>The <c>agent preview</c> operation.</summary>
    Preview,

    /// <summary>The <c>agent apply</c> operation.</summary>
    Apply,

    /// <summary>The <c>agent reject</c> operation.</summary>
    Reject,

    /// <summary>The <c>agent rollback</c> operation.</summary>
    Rollback,

    /// <summary>The <c>agent import</c> operation.</summary>
    Import,

    /// <summary>The <c>agent compare</c> operation.</summary>
    CompareAnalyze,

    /// <summary>The <c>agent observe diff/compare --against</c> operation.</summary>
    CompareRevisions,

    /// <summary>The <c>agent finish</c> operation.</summary>
    Finish,

    /// <summary>The <c>agent ruling</c> operation.</summary>
    Ruling
}
