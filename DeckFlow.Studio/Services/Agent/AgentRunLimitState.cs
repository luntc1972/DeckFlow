using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.Models.Agent;

namespace DeckFlow.Studio.Services.Agent;

internal sealed class AgentRunLimitState(
    AgentRunStatusSummary status,
    DateTimeOffset now,
    TimeZoneInfo zone,
    bool isPreview = false,
    DateTimeOffset? observationsRanOutAt = null,
    DateTimeOffset? proposalsRanOutAt = null,
    DateTimeOffset? acceptedRevisionsRanOutAt = null)
{
    internal enum LimitKind
    {
        None,
        Deadline,
        Budget
    }

    private readonly bool _deadlinePassed = status.State == AgentWorkbenchRunState.DeadlineExpired || now >= status.Deadline;

    internal DateTimeOffset? ObservationsRanOutAt { get; } = observationsRanOutAt;

    internal DateTimeOffset? ProposalsRanOutAt { get; } = proposalsRanOutAt;

    internal DateTimeOffset? AcceptedRevisionsRanOutAt { get; } = acceptedRevisionsRanOutAt;

    internal AgentWorkbenchRunState RunState => status.State == AgentWorkbenchRunState.Finalized
        ? AgentWorkbenchRunState.Finalized
        : _deadlinePassed
            ? AgentWorkbenchRunState.DeadlineExpired
            : status.Budget.Proposals.Exhausted && status.Budget.AcceptedRevisions.Exhausted
                ? AgentWorkbenchRunState.BudgetExhausted
                : AgentWorkbenchRunState.Active;

    internal LimitKind Kind => (isPreview, RunState) switch
    {
        (false, AgentWorkbenchRunState.DeadlineExpired) => LimitKind.Deadline,
        (false, AgentWorkbenchRunState.BudgetExhausted) => LimitKind.Budget,
        _ => LimitKind.None
    };

    internal bool IsBlocked(AgentWorkbenchOperation operation) =>
        AgentWorkbenchOperationCatalog.IsBlockedByBudget(operation, status.Budget, _deadlinePassed, ownerAuthorized: false);

    internal string? GetReason(AgentWorkbenchOperation operation)
    {
        if (!IsBlocked(operation))
        {
            return null;
        }

        if (_deadlinePassed)
        {
            var ended = AgentRunClockText.Format(status.Deadline, AgentWorkbenchRunState.DeadlineExpired, now, zone)!;
            return $"The deadline passed at {ended["Ended ".Length..]}.";
        }

        var budget = status.Budget;
        var gate = AgentWorkbenchOperationCatalog.GetRule(operation).ExhaustionGate;
        var counters = new (AgentBudgetCounterSnapshot Counter, string Label)[]
        {
            (budget.Observations, "observations"),
            (budget.Proposals, "proposals"),
            (budget.AcceptedRevisions, "accepted revisions")
        };
        var spent = gate switch
        {
            AgentWorkbenchExhaustionGate.Proposals => counters.Skip(1).Take(1),
            AgentWorkbenchExhaustionGate.AcceptedRevisions => counters.Skip(2),
            _ => counters.AsEnumerable()
        };

        var (counter, label) = spent.Where(entry => entry.Counter.Exhausted)
            .OrderBy(entry => entry.Counter.Limit != 0).First();
        return counter.Limit == 0
            ? $"{char.ToUpperInvariant(label[0])}{label[1..]} are not allowed in this run."
            : $"No {label} left in this run.";
    }
}
