using System.Text.Json.Nodes;
using Bunit;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.Models.Agent;
using DeckFlow.Studio.Services.Agent;
using Microsoft.Extensions.DependencyInjection;
using static DeckFlow.Studio.Tests.Services.Agent.AgentRunServiceTests;

namespace DeckFlow.Studio.Tests.Services.Agent;

/// <summary>Checks Studio's limit decisions against ADR-0012 and the CLI status contract.</summary>
public sealed class AgentRunExhaustionWiringTests
{
    /// <summary>Crosses every operation with spent counters, zero limits, and deadline boundaries.</summary>
    public static IEnumerable<object[]> Cases()
    {
        foreach (var operation in Enum.GetValues<AgentWorkbenchOperation>())
        {
            yield return [operation, 0, 0, -TimeSpan.TicksPerMinute];
            yield return [operation, 1, 0, -TimeSpan.TicksPerMinute];
            yield return [operation, 2, 0, -TimeSpan.TicksPerMinute];
            yield return [operation, 4, 0, -TimeSpan.TicksPerMinute];
            yield return [operation, 7, 0, -TimeSpan.TicksPerMinute];
            yield return [operation, 0, 1, -TimeSpan.TicksPerMinute];
            yield return [operation, 0, 2, -TimeSpan.TicksPerMinute];
            yield return [operation, 0, 4, -TimeSpan.TicksPerMinute];
            yield return [operation, 0, 7, -TimeSpan.TicksPerMinute];
            yield return [operation, 0, 0, -1L];
            yield return [operation, 0, 0, 0L];
            yield return [operation, 7, 0, 0L];
        }
    }

    /// <summary>Checks both operation gating and the projected run state.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public void GetLimitState_CoreBudgetCases_MatchesCore(AgentWorkbenchOperation operation, int charged, int zero, long ticks)
    {
        var (catalogGate, budgetGate) = Gates(operation);
        Assert.Equal(catalogGate, AgentWorkbenchOperationCatalog.GetRule(operation).ExhaustionGate);

        var deadline = RunStartedAt.AddMinutes(5);
        var clock = ClockAt(deadline.AddTicks(ticks));
        var now = clock.GetUtcNow();
        var limits = new AgentBudget
        {
            Observations = (zero & 1) == 0 ? 1 : 0,
            Proposals = (zero & 2) == 0 ? 1 : 0,
            AcceptedRevisions = (zero & 4) == 0 ? 1 : 0
        };
        var state = new AgentRunState
        {
            RunId = Guid.NewGuid(),
            CurrentRevisionId = Guid.NewGuid(),
            RunSpec = new() { Authorization = new() { Budget = new() { Deadline = deadline, Limits = limits } } },
            Reservations = [new()
            {
                ReservationId = Guid.NewGuid(),
                Operation = AgentOperation.Observe,
                CreatedAt = RunStartedAt,
                Cost = new() { Observations = charged & 1, Proposals = (charged >> 1) & 1, AcceptedRevisions = (charged >> 2) & 1 }
            }]
        };
        var used = state.GetChargedCost();
        var reported = new AgentRunStatusSummary
        {
            CurrentRevisionId = state.CurrentRevisionId,
            Deadline = deadline,
            State = AgentWorkbenchRunState.Active,
            Budget = new()
            {
                Observations = Counter(limits.Observations, used.Observations),
                Proposals = Counter(limits.Proposals, used.Proposals),
                AcceptedRevisions = Counter(limits.AcceptedRevisions, used.AcceptedRevisions)
            }
        };
        var evaluation = new AgentRunLimitState(reported, now, clock.LocalTimeZone);
        var blocked = budgetGate is { } gate && AgentRunBudgetRule.GetBudgetError(state, now, gate) is not null;

        Assert.Equal(blocked, evaluation.IsBlocked(operation));
        Assert.Equal(blocked, evaluation.GetReason(operation) is not null);
        var coreState = AgentRunBudgetRule.GetRunState(state, now);
        Assert.Equal(coreState, evaluation.RunState);
        var expectedText = coreState switch
        {
            AgentWorkbenchRunState.BudgetExhausted => "Budget exhausted",
            AgentWorkbenchRunState.DeadlineExpired => "Deadline expired",
            _ => "Active"
        };
        Assert.Equal(expectedText, AgentDisplayText.Format(evaluation.RunState));
    }

    /// <summary>Checks the reason and dispatch using CLI-reported counters.</summary>
    [Fact]
    public async Task ObserveAsync_CliReportsSpentObservations_RefusesPreviouslyAvailableDispatch()
    {
        using var host = new WorkbenchHost(RunStartedAt);
        var active = await host.LoadAsync(AgentWorkbenchRunState.Active);
        Assert.True(host.Coordinator.IsEnabled(active, AgentWorkbenchOperation.Observe));

        var spent = await host.LoadAsync(AgentWorkbenchRunState.BudgetExhausted, spent: true);
        var evaluation = Assert.IsType<AgentRunLimitState>(host.Coordinator.GetLimitState(spent));
        Assert.Equal("Budget exhausted", spent.Run.State);
        Assert.Equal("No observations left in this run.", evaluation.GetReason(AgentWorkbenchOperation.Observe));
        Assert.Equal("This action is unavailable.", await host.Coordinator.ObserveAsync(host.Observation));
        Assert.Equal(2, host.InvocationCount);
    }

    /// <summary>Checks a CLI deadline expiry even when the local clock is behind.</summary>
    [Fact]
    public async Task GetLimitState_ReportedDeadlineExpiryWithClockBehind_BlocksEveryGatedAction()
    {
        using var host = new WorkbenchHost(RunStartedAt.AddMinutes(4));
        var snapshot = await host.LoadAsync(AgentWorkbenchRunState.DeadlineExpired);
        var evaluation = Assert.IsType<AgentRunLimitState>(host.Coordinator.GetLimitState(snapshot));
        Assert.Equal(AgentRunLimitState.LimitKind.Deadline, evaluation.Kind);
        foreach (var operation in Enum.GetValues<AgentWorkbenchOperation>())
        {
            var gated = Gates(operation).BudgetGate is not null;
            Assert.Equal(gated, evaluation.IsBlocked(operation));
            Assert.Equal(gated ? "The deadline passed at 16:05." : null, evaluation.GetReason(operation));
        }

        var preview = snapshot with { IsPreview = true };
        var previewEvaluation = Assert.IsType<AgentRunLimitState>(host.Coordinator.GetLimitState(preview));
        Assert.Equal(AgentRunLimitState.LimitKind.None, previewEvaluation.Kind);
        Assert.True(previewEvaluation.IsBlocked(AgentWorkbenchOperation.Observe));
        Assert.False(host.Coordinator.IsEnabled(preview, AgentWorkbenchOperation.Finish));

        var historicalRevision = Guid.NewGuid().ToString();
        Assert.Equal("This action is unavailable.", await host.Coordinator.ObserveAsync(host.Observation));
        Assert.Equal("This action is unavailable.", await host.Coordinator.PreviewAsync(new()
        {
            RunId = host.Observation.RunId,
            ChangeSet = new() { BaseRevisionId = host.Observation.RevisionId }
        }));
        var proposal = new AgentWorkbenchProposal(new string('a', 64), "base", "candidate", [], [],
            false, true, AgentDisplayStatus.Pass, "Displayed proposal")
        {
            Status = AgentStoredProposalStatus.Pending
        };
        Assert.Equal("This action is unavailable.", (await host.Coordinator.AcceptAsync(snapshot, proposal)).Message);
        Assert.Equal("This action is unavailable.", await host.Coordinator.RollbackAsync(snapshot, historicalRevision));
        Assert.Equal("This action is unavailable.", await host.Coordinator.CompareAsync(snapshot, historicalRevision));
        Assert.Equal(1, host.InvocationCount);
    }

    /// <summary>Checks that dispatch re-evaluates a captured render decision.</summary>
    [Fact]
    public async Task ObserveAsync_ClockCrossesDeadlineAfterEvaluation_RefusesDispatchAndPreservesCapturedResult()
    {
        using var host = new WorkbenchHost(RunStartedAt.AddMinutes(5).AddTicks(-1));
        var snapshot = await host.LoadAsync(AgentWorkbenchRunState.Active);
        var captured = Assert.IsType<AgentRunLimitState>(host.Coordinator.GetLimitState(snapshot));
        host.Clock.Advance(TimeSpan.FromTicks(2));

        Assert.False(captured.IsBlocked(AgentWorkbenchOperation.Observe));
        Assert.Null(captured.GetReason(AgentWorkbenchOperation.Observe));
        Assert.Equal(AgentRunLimitState.LimitKind.None, captured.Kind);
        Assert.Equal("This action is unavailable.", await host.Coordinator.ObserveAsync(host.Observation));
        var current = Assert.IsType<AgentRunLimitState>(host.Coordinator.GetLimitState(snapshot));
        Assert.True(current.IsBlocked(AgentWorkbenchOperation.Observe));
        Assert.Equal("The deadline passed at 16:05.", current.GetReason(AgentWorkbenchOperation.Observe));
        Assert.Equal(AgentRunLimitState.LimitKind.Deadline, current.Kind);
        Assert.Equal(1, host.InvocationCount);
    }

    private static (AgentWorkbenchExhaustionGate CatalogGate, AgentRunBudgetGate? BudgetGate) Gates(
        AgentWorkbenchOperation operation) => operation switch
        {
            AgentWorkbenchOperation.DraftRunSpec or AgentWorkbenchOperation.Initialize or AgentWorkbenchOperation.Status
                or AgentWorkbenchOperation.Reject or AgentWorkbenchOperation.CompareAnalyze or AgentWorkbenchOperation.Finish
                or AgentWorkbenchOperation.Ruling =>
                (AgentWorkbenchExhaustionGate.None, null),
            AgentWorkbenchOperation.Preview => (AgentWorkbenchExhaustionGate.DeadlineOnly, AgentRunBudgetGate.Preview),
            AgentWorkbenchOperation.Import => (AgentWorkbenchExhaustionGate.Proposals, AgentRunBudgetGate.Import),
            AgentWorkbenchOperation.Apply => (AgentWorkbenchExhaustionGate.AcceptedRevisions, AgentRunBudgetGate.Apply),
            AgentWorkbenchOperation.Observe or AgentWorkbenchOperation.Discover or AgentWorkbenchOperation.Rollback
                or AgentWorkbenchOperation.CompareRevisions => (AgentWorkbenchExhaustionGate.AnyCounter, AgentRunBudgetGate.AnyCounter),
            _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, "Map the new operation to its Core budget gate.")
        };

    private static AgentBudgetCounterSnapshot Counter(int limit, int used) =>
        new() { Limit = limit, Used = used, Remaining = limit - used, Exhausted = used >= limit };

    private static ManualAgentTimeProvider ClockAt(DateTimeOffset now)
    {
        var clock = new ManualAgentTimeProvider { Zone = TimeZoneInfo.Utc };
        clock.Advance(now - clock.GetUtcNow());
        return clock;
    }

    private sealed class WorkbenchHost : BunitContext, IDisposable
    {
        private readonly string _root = Directory.CreateTempSubdirectory("deckflow-studio-limits-").FullName;
        private readonly FakeAgentCliRunner _runner = new();

        internal WorkbenchHost(DateTimeOffset now)
        {
            Clock = ClockAt(now);
            Services.AddSingleton<TimeProvider>(Clock);
            Services.AddStoreBackedAgentWorkbench(_root);
            Services.AddSingleton<IAgentCliRunner>(_runner);
            var actions = new FakeAgentServices(AgentMode.Tune);
            Services.AddSingleton<IAgentProposalService>(actions);
            Services.AddSingleton<IAgentObservationService>(actions);
            var (runId, revisionId) = WriteRun(_root, Services, AgentMode.Tune);
            Observation = new() { RunId = runId, RevisionId = revisionId, Tool = AgentObservationTool.CommanderCategories };
        }

        internal ManualAgentTimeProvider Clock { get; }
        internal AgentObserveRequest Observation { get; }
        internal int InvocationCount => _runner.Invocations.Count;
        internal AgentWorkbenchCoordinator Coordinator => Services.GetRequiredService<AgentWorkbenchCoordinator>();

        internal async Task<AgentWorkbenchSnapshot> LoadAsync(AgentWorkbenchRunState state, bool spent = false)
        {
            var reply = JsonNode.Parse(StatusReply(Observation.RunId, Observation.RevisionId))!;
            var status = reply["status"]!;
            status["state"] = state.ToString();
            if (spent)
            {
                var budget = status["budget"]!;
                foreach (var counter in new[] { "observations", "proposals", "acceptedRevisions" })
                {
                    budget["used"]![counter] = 1;
                    budget["remaining"]![counter] = 0;
                }
                budget["exhaustedCounters"] = new JsonArray("Observations", "Proposals", "AcceptedRevisions");
            }

            _runner.Enqueue(CliResult(AgentCliCompletion.Exited, 0, reply.ToJsonString()));
            return Assert.IsType<AgentWorkbenchSnapshot>(await Coordinator.LoadAsync(Observation.RunId.ToString()));
        }

        void IDisposable.Dispose()
        {
            try
            {
                base.Dispose();
            }
            finally
            {
                Directory.Delete(_root, recursive: true);
            }
        }
    }
}
