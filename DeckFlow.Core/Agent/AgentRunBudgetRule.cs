using DeckFlow.Core.Agent.Workbench;

namespace DeckFlow.Core.Agent;

/// <summary>Evaluates the sealed budget and projects the run's reported state.</summary>
public static class AgentRunBudgetRule
{
    /// <summary>Gets when each positive budget limit was first reached in reservation order.</summary>
    public static (DateTimeOffset? Observations, DateTimeOffset? Proposals, DateTimeOffset? AcceptedRevisions)
        GetRunOutTimes(AgentRunState state)
    {
        var limits = state.RunSpec.Authorization.Budget.Limits;
        long observations = 0;
        long proposals = 0;
        long acceptedRevisions = 0;
        (DateTimeOffset? Observations, DateTimeOffset? Proposals, DateTimeOffset? AcceptedRevisions) times = default;

        foreach (var reservation in state.Reservations)
        {
            observations += reservation.Cost.Observations;
            proposals += reservation.Cost.Proposals;
            acceptedRevisions += reservation.Cost.AcceptedRevisions;

            if (limits.Observations > 0 && observations >= limits.Observations)
            {
                times.Observations ??= reservation.CreatedAt;
            }

            if (limits.Proposals > 0 && proposals >= limits.Proposals)
            {
                times.Proposals ??= reservation.CreatedAt;
            }

            if (limits.AcceptedRevisions > 0 && acceptedRevisions >= limits.AcceptedRevisions)
            {
                times.AcceptedRevisions ??= reservation.CreatedAt;
            }
        }

        return times;
    }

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
