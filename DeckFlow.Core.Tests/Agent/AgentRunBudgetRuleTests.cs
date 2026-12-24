using DeckFlow.Core.Agent;
using Xunit;

namespace DeckFlow.Core.Tests.Agent;

/// <summary>Checks shared budget gates and the CLI status strings.</summary>
public sealed class AgentRunBudgetRuleTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    /// <summary>Gives the deadline precedence over exhausted counters for every gate.</summary>
    [Theory]
    [InlineData(AgentRunBudgetGate.AnyCounter)]
    [InlineData(AgentRunBudgetGate.Preview)]
    [InlineData(AgentRunBudgetGate.Import)]
    [InlineData(AgentRunBudgetGate.Apply)]
    [InlineData(AgentRunBudgetGate.Status)]
    public void GetBudgetError_DeadlineReached_ReturnsDeadlineExpired(AgentRunBudgetGate gate)
    {
        var state = CreateState(AgentOperation.Observe, AgentOperation.Preview, AgentOperation.Apply);

        Assert.Equal(AgentErrorCode.DeadlineExpired, AgentRunBudgetRule.GetBudgetError(state, Now.AddMinutes(5), gate));
    }

    /// <summary>Checks both proposal and revision capacity for status.</summary>
    [Fact]
    public void GetBudgetError_Status_RequiresBothProposalsAndRevisionsSpent()
    {
        Assert.Null(AgentRunBudgetRule.GetBudgetError(CreateState(AgentOperation.Preview), Now, AgentRunBudgetGate.Status));
        Assert.Null(AgentRunBudgetRule.GetBudgetError(CreateState(AgentOperation.Apply), Now, AgentRunBudgetGate.Status));
        Assert.Equal(AgentErrorCode.BudgetExhausted,
            AgentRunBudgetRule.GetBudgetError(CreateState(AgentOperation.Preview, AgentOperation.Apply), Now, AgentRunBudgetGate.Status));
    }

    /// <summary>Allows previews before the deadline even when all counters are spent.</summary>
    [Fact]
    public void GetBudgetError_Preview_IgnoresSpentCounters()
    {
        var state = CreateState(AgentOperation.Observe, AgentOperation.Preview, AgentOperation.Apply);

        Assert.Null(AgentRunBudgetRule.GetBudgetError(state, Now, AgentRunBudgetGate.Preview));
    }

    /// <summary>Checks only the relevant counter for import and apply.</summary>
    [Theory]
    [InlineData(AgentRunBudgetGate.Import, AgentOperation.Preview, AgentErrorCode.BudgetExhausted)]
    [InlineData(AgentRunBudgetGate.Import, AgentOperation.Apply, null)]
    [InlineData(AgentRunBudgetGate.Import, AgentOperation.Observe, null)]
    [InlineData(AgentRunBudgetGate.Apply, AgentOperation.Apply, AgentErrorCode.BudgetExhausted)]
    [InlineData(AgentRunBudgetGate.Apply, AgentOperation.Preview, null)]
    [InlineData(AgentRunBudgetGate.Apply, AgentOperation.Observe, null)]
    public void GetBudgetError_ImportAndApply_CheckOnlyTheirCounter(
        AgentRunBudgetGate gate, AgentOperation operation, AgentErrorCode? expected)
    {
        Assert.Equal(expected, AgentRunBudgetRule.GetBudgetError(CreateState(operation), Now, gate));
    }

    /// <summary>Reports exhaustion when any one counter is spent.</summary>
    [Theory]
    [InlineData(AgentOperation.Observe)]
    [InlineData(AgentOperation.Preview)]
    [InlineData(AgentOperation.Apply)]
    public void GetBudgetError_AnyCounter_ReportsExhaustionForEachCounter(AgentOperation operation)
    {
        Assert.Null(AgentRunBudgetRule.GetBudgetError(CreateState(), Now, AgentRunBudgetGate.AnyCounter));
        Assert.Equal(AgentErrorCode.BudgetExhausted,
            AgentRunBudgetRule.GetBudgetError(CreateState(operation), Now, AgentRunBudgetGate.AnyCounter));
    }

    /// <summary>Preserves the status envelope strings, including finalization after the deadline.</summary>
    [Fact]
    public void GetRunState_EachState_ToStringMatchesCliStatusString()
    {
        var exhausted = CreateState(AgentOperation.Preview, AgentOperation.Apply);
        var finalized = exhausted with
        {
            Finalization = new AgentRunFinalization
            {
                SelectedRevisionId = exhausted.CurrentRevisionId,
                DeckHash = exhausted.RunSpec.InitialDeckHash,
                FinalizedAt = Now
            }
        };
        var afterDeadline = Now.AddMinutes(6);

        Assert.Equal("Finalized", AgentRunBudgetRule.GetRunState(finalized, afterDeadline).ToString());
        Assert.Equal("DeadlineExpired", AgentRunBudgetRule.GetRunState(exhausted, afterDeadline).ToString());
        Assert.Equal("BudgetExhausted", AgentRunBudgetRule.GetRunState(exhausted, Now).ToString());
        Assert.Equal("Active", AgentRunBudgetRule.GetRunState(CreateState(AgentOperation.Preview), Now).ToString());
    }

    /// <summary>Records the first threshold crossing in stored order for each positive limit.</summary>
    [Theory]
    [InlineData(0, 2)]
    [InlineData(1, 2)]
    [InlineData(4, 2)]
    [InlineData(1, 0)]
    public void GetRunOutTimes_ReservationsReachZeroPartialAndSpentLimits_ReturnsFirstCrossings(
        int observationLimit, int acceptedRevisionLimit)
    {
        var state = CreateState();
        var spec = state.RunSpec;
        var authorization = spec.Authorization;
        var budget = authorization.Budget;
        state = state with
        {
            RunSpec = spec with
            {
                Authorization = authorization with
                {
                    Budget = budget with
                    {
                        Limits = budget.Limits with { Observations = observationLimit, Proposals = 2, AcceptedRevisions = acceptedRevisionLimit }
                    }
                }
            },
            Reservations =
            [
                Reservation(Now, new() { Observations = 1, Proposals = 1, AcceptedRevisions = 3 }),
                Reservation(Now.AddMinutes(1), new() { Proposals = 1 }),
                Reservation(Now.AddMinutes(-1), new() { Proposals = 1, AcceptedRevisions = 1 })
            ]
        };

        var times = AgentRunBudgetRule.GetRunOutTimes(state);

        Assert.Equal<DateTimeOffset?>(observationLimit == 1 ? Now : null, times.Observations);
        Assert.Equal<DateTimeOffset?>(Now.AddMinutes(1), times.Proposals);
        Assert.Equal<DateTimeOffset?>(acceptedRevisionLimit == 0 ? null : Now, times.AcceptedRevisions);

        static AgentReservation Reservation(DateTimeOffset createdAt, AgentCost cost) => new()
        {
            ReservationId = Guid.NewGuid(),
            Operation = AgentOperation.Preview,
            CreatedAt = createdAt,
            Cost = cost
        };
    }

    private static AgentRunState CreateState(params AgentOperation[] operations)
    {
        var runId = Guid.NewGuid();
        return new AgentRunState
        {
            RunId = runId,
            CurrentRevisionId = Guid.NewGuid(),
            RunSpec = new AgentRunSpec
            {
                RunId = runId,
                InitialDeckHash = "initial-deck",
                Authorization = new AgentRunAuthorization
                {
                    Budget = new AgentBudgetSeal
                    {
                        Limits = new AgentBudget { Observations = 1, Proposals = 1, AcceptedRevisions = 1, Duration = TimeSpan.FromMinutes(5) },
                        StartedAt = Now,
                        Deadline = Now.AddMinutes(5)
                    }
                }
            },
            Reservations = operations.Select(operation => new AgentReservation
            {
                ReservationId = Guid.NewGuid(),
                Operation = operation,
                Cost = AgentCostTable.For(operation),
                CreatedAt = Now
            }).ToArray()
        };
    }
}
