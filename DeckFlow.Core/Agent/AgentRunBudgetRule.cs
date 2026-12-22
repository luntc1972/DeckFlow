using DeckFlow.Core.Agent.Workbench;

namespace DeckFlow.Core.Agent;

/// <summary>Evaluates the sealed budget and projects the run's reported state.</summary>
public static class AgentRunBudgetRule
{
    /// <summary>Returns the deadline or exhaustion error for the specified gate, if any.</summary>
    public static AgentErrorCode? GetBudgetError(AgentRunState state, DateTimeOffset now, AgentRunBudgetGate gate)
    {
        var seal = state.RunSpec.Authorization.Budget;
        if (now >= seal.Deadline)
        {
            return AgentErrorCode.DeadlineExpired;
        }

        var used = state.GetChargedCost();
        var proposalsSpent = used.Proposals >= seal.Limits.Proposals;
        var revisionsSpent = used.AcceptedRevisions >= seal.Limits.AcceptedRevisions;
        var exhausted = gate switch
        {
            // Why: The store checks Proposal capacity only after a preview cache miss.
            AgentRunBudgetGate.Preview => false,
            AgentRunBudgetGate.Import => proposalsSpent,
            AgentRunBudgetGate.Apply => revisionsSpent,
            AgentRunBudgetGate.Status => proposalsSpent && revisionsSpent,
            _ => proposalsSpent || revisionsSpent || used.Observations >= seal.Limits.Observations
        };
        return exhausted ? AgentErrorCode.BudgetExhausted : null;
    }

    /// <summary>Returns the reported run state, giving finalization precedence over budget errors.</summary>
    public static AgentWorkbenchRunState GetRunState(AgentRunState state, DateTimeOffset now)
    {
        if (state.Finalization is not null)
        {
            return AgentWorkbenchRunState.Finalized;
        }

        return GetBudgetError(state, now, AgentRunBudgetGate.Status) switch
        {
            AgentErrorCode.DeadlineExpired => AgentWorkbenchRunState.DeadlineExpired,
            AgentErrorCode.BudgetExhausted => AgentWorkbenchRunState.BudgetExhausted,
            _ => AgentWorkbenchRunState.Active
        };
    }
}
