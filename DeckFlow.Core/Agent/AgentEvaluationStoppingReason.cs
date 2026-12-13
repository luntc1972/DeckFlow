namespace DeckFlow.Core.Agent;

/// <summary>Why evaluation can stop at the current result.</summary>
public enum AgentEvaluationStoppingReason
{
    /// <summary>The baseline already meets the objective and no edit was proposed.</summary>
    AlreadySatisfied,

    /// <summary>The accepted candidate meets the objective.</summary>
    Satisfied,

    /// <summary>A rule violation or unknown required evidence prevents acceptance.</summary>
    Blocked,

    /// <summary>The caller reports that the search or budget is exhausted.</summary>
    Exhausted,

    /// <summary>Evaluation found no policy-supported progress in the candidates considered.</summary>
    NoImprovementAmongEvaluated,

    /// <summary>Sealed constraints prove that revision changes cannot produce a legal deck.</summary>
    BlockedInfeasible
}
