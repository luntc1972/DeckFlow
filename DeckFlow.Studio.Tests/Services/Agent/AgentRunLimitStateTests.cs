using System.Text.Json;
using System.Text.Json.Nodes;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.Models.Agent;
using DeckFlow.Studio.Services.Agent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static DeckFlow.Studio.Tests.Services.Agent.AgentRunServiceTests;

namespace DeckFlow.Studio.Tests.Services.Agent;

/// <summary>Checks limit presentation and reason precedence.</summary>
public sealed class AgentRunLimitStateTests
{
    private static readonly DateTimeOffset Deadline = new(2026, 12, 23, 17, 40, 0, TimeSpan.Zero);

    /// <summary>Picks the earliest priority and then the first counter at that priority.</summary>
    [Theory]
    [InlineData(1, 1, 1, "No observations left in this run.")]
    [InlineData(2, 1, 1, "No proposals left in this run.")]
    [InlineData(2, 2, 1, "No accepted revisions left in this run.")]
    [InlineData(1, 0, 0, "Proposals are not allowed in this run.")]
    [InlineData(0, 0, 0, "Observations are not allowed in this run.")]
    [InlineData(1, 1, 0, "Accepted revisions are not allowed in this run.")]
    public void GetReason_MultipleCounterStates_UsesPriorityAndCounterOrder(
        int observations, int proposals, int revisions, string expected)
    {
        var state = Evaluate(Status(observations, proposals, revisions));
        Assert.Equal(expected, state.GetReason(AgentWorkbenchOperation.Observe));
    }

    /// <summary>Uses only the counter for a counter-specific gate.</summary>
    [Fact]
    public void GetReason_CounterSpecificGates_UseOnlyTheirOwnCounter()
    {
        var state = Evaluate(Status(0, 1, 1));

        Assert.Equal("No proposals left in this run.", state.GetReason(AgentWorkbenchOperation.Import));
        Assert.Equal("No accepted revisions left in this run.", state.GetReason(AgentWorkbenchOperation.Apply));
        Assert.Null(state.GetReason(AgentWorkbenchOperation.Preview));
    }

    /// <summary>Displays the deadline before either type of counter reason.</summary>
    [Theory]
    [InlineData(0, "19:40", "Ended 19:40", "The deadline passed at 19:40.")]
    [InlineData(1, "23 Dec 19:40", "Ended 23 Dec 19:40", "The deadline passed at 23 Dec 19:40.")]
    public void GetReason_DeadlineAndExhaustedCounters_UsesLocalDeadlineWithDateWhenNeeded(
        int daysLater, string time, string header, string expected)
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("Test +02", TimeSpan.FromHours(2), "Test +02", "Test +02");
        var now = Deadline.AddDays(daysLater);
        var state = Evaluate(Status(0, 1, 1), now, zone);

        Assert.Equal(time, AgentRunClockText.FormatLocalTime(Deadline, now, zone));
        Assert.Equal(header, AgentRunClockText.Format(Deadline, AgentWorkbenchRunState.DeadlineExpired, now, zone));

        Assert.Equal(expected, state.GetReason(AgentWorkbenchOperation.Observe));
        Assert.Equal(AgentRunLimitState.LimitKind.Deadline, state.Kind);
    }

    /// <summary>Treats the exhausted flag as authoritative even for a zero limit.</summary>
    [Fact]
    public void GetReason_UnexhaustedZeroLimit_AllowsEveryOperation()
    {
        var status = Status(0, 0, 0);
        var counter = status.Budget.Observations with { Exhausted = false };
        var state = Evaluate(status with
        {
            Budget = new() { Observations = counter, Proposals = counter, AcceptedRevisions = counter }
        });
        foreach (var operation in Enum.GetValues<AgentWorkbenchOperation>())
        {
            Assert.False(state.IsBlocked(operation));
            Assert.Null(state.GetReason(operation));
        }

        Assert.Equal(AgentRunLimitState.LimitKind.None, state.Kind);
    }

    /// <summary>Shows a budget banner only when both revision-writing counters are exhausted.</summary>
    [Theory]
    [InlineData(1, 2, 2, false)]
    [InlineData(2, 1, 2, false)]
    [InlineData(2, 2, 1, false)]
    [InlineData(2, 1, 1, true)]
    [InlineData(2, 0, 0, true)]
    public void Kind_ExhaustedCounters_RequiresBothProposalsAndAcceptedRevisions(
        int observations, int proposals, int revisions, bool hasBanner)
    {
        var state = Evaluate(Status(observations, proposals, revisions));
        Assert.Equal(hasBanner ? AgentRunLimitState.LimitKind.Budget : AgentRunLimitState.LimitKind.None, state.Kind);
    }

    /// <summary>Checks that a spent budget before the deadline does not surface a banner for finalized or preview runs.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Kind_FinalizedOrPreviewWithSpentBudgetBeforeDeadline_ReturnsNone(bool preview)
    {
        var status = Status(1, 1, 1) with
        {
            State = preview ? AgentWorkbenchRunState.BudgetExhausted : AgentWorkbenchRunState.Finalized
        };
        var clock = new ManualAgentTimeProvider { Zone = TimeZoneInfo.Utc };
        clock.Advance(Deadline.AddMinutes(-1) - clock.GetUtcNow());
        var state = Evaluate(status, clock.GetUtcNow(), clock.LocalTimeZone, preview);

        Assert.Equal(AgentRunLimitState.LimitKind.None, state.Kind);
    }

    /// <summary>Suppresses banners without changing the deadline rule for operations.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Kind_FinalizedOrPreviewWithPassedDeadline_HidesBannerAndKeepsActionReason(bool preview)
    {
        var status = Status(1, 1, 1) with
        {
            State = preview ? AgentWorkbenchRunState.BudgetExhausted : AgentWorkbenchRunState.Finalized
        };
        var state = Evaluate(status, Deadline, preview: preview);

        Assert.Equal(AgentRunLimitState.LimitKind.None, state.Kind);
        Assert.Equal("The deadline passed at 17:40.", state.GetReason(AgentWorkbenchOperation.Preview));
        Assert.Equal(preview ? AgentWorkbenchRunState.DeadlineExpired : AgentWorkbenchRunState.Finalized, state.RunState);
    }

    /// <summary>Keeps the time of each exhausted counter independently, including unknown times.</summary>
    [Fact]
    public void GetLimitState_SomeRunOutTimesSupplied_PreservesKnownAndUnknownTimes()
    {
        var clock = new ManualAgentTimeProvider { Zone = TimeZoneInfo.Utc };
        clock.Advance(Deadline.AddMinutes(-1) - clock.GetUtcNow());
        var observationsRanOutAt = clock.GetUtcNow().AddMinutes(-2);
        var revisionsRanOutAt = clock.GetUtcNow().AddMinutes(-1);
        var state = new AgentRunLimitState(Status(1, 1, 1), clock.GetUtcNow(), clock.LocalTimeZone,
            observationsRanOutAt: observationsRanOutAt, acceptedRevisionsRanOutAt: revisionsRanOutAt);

        Assert.Equal((DateTimeOffset?)observationsRanOutAt, state.ObservationsRanOutAt);
        Assert.Null(state.ProposalsRanOutAt);
        Assert.Equal((DateTimeOffset?)revisionsRanOutAt, state.AcceptedRevisionsRanOutAt);
    }

    /// <summary>Loads the positive thresholds and leaves a zero threshold without a timestamp.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task LoadAsync_BudgetExhausted_ReturnsTimesForPositiveLimits(int proposalLimit)
    {
        using var run = new StoredRun(proposalLimit);
        DateTimeOffset? proposalTime = proposalLimit == 0 ? null : run.ReserveProposal();
        run.EnqueueStatus(AgentWorkbenchRunState.BudgetExhausted);

        var snapshot = Assert.IsType<AgentWorkbenchSnapshot>(await run.Coordinator.LoadAsync(run.Key));
        var state = Assert.IsType<AgentRunLimitState>(run.Coordinator.GetLimitState(snapshot));

        Assert.Equal(proposalTime, state.ProposalsRanOutAt);
        Assert.Equal<DateTimeOffset?>(run.RevisionTime, state.AcceptedRevisionsRanOutAt);
        Assert.Null(state.ObservationsRanOutAt);
        Assert.Equal(2, run.ExtraReadProbe.ReadCount);
    }

    /// <summary>Refreshes the timing data when Preview returns a status on the same revision.</summary>
    [Fact]
    public async Task PreviewAsync_SameRevisionStatusChanges_ReadsTimesOnlyWhenBudgetExhausted()
    {
        using var run = new StoredRun();
        run.EnqueueStatus(AgentWorkbenchRunState.Active);
        var initial = Assert.IsType<AgentWorkbenchSnapshot>(await run.Coordinator.LoadAsync(run.Key));
        Assert.Equal(1, run.ExtraReadProbe.ReadCount);

        var request = new AgentPreviewRequest { RunId = run.RunId, ChangeSet = new() { BaseRevisionId = run.RevisionId } };
        var proposalTime = run.ReserveProposal();
        run.Preview.Status = run.StatusSummary(AgentWorkbenchRunState.BudgetExhausted);
        await run.Coordinator.PreviewAsync(request);

        var exhausted = Assert.IsType<AgentWorkbenchSnapshot>(run.Coordinator.GetSnapshot(run.Key));
        Assert.Equal(initial.CurrentRevisionId, exhausted.CurrentRevisionId);
        Assert.Equal(AgentWorkbenchRunState.BudgetExhausted, exhausted.Run.RunState);
        var state = Assert.IsType<AgentRunLimitState>(run.Coordinator.GetLimitState(exhausted));
        Assert.Equal<DateTimeOffset?>(proposalTime, state.ProposalsRanOutAt);
        Assert.Equal<DateTimeOffset?>(run.RevisionTime, state.AcceptedRevisionsRanOutAt);
        Assert.Equal(2, run.ExtraReadProbe.ReadCount);

        run.Preview.Status = run.StatusSummary(AgentWorkbenchRunState.DeadlineExpired);
        await run.Coordinator.PreviewAsync(request);

        var expired = Assert.IsType<AgentWorkbenchSnapshot>(run.Coordinator.GetSnapshot(run.Key));
        Assert.Equal(AgentWorkbenchRunState.DeadlineExpired, expired.Run.RunState);
        AssertTimesUnknown(Assert.IsType<AgentRunLimitState>(run.Coordinator.GetLimitState(expired)));
        Assert.Equal(2, run.ExtraReadProbe.ReadCount);
        Assert.Single(run.Runner.Invocations);
    }

    /// <summary>Keeps a successful status load when the extra read cannot find the state file.</summary>
    [Fact]
    public async Task LoadAsync_RunFileDisappearsAfterStatus_ReturnsUnknownTimesWithoutFailure()
    {
        using var run = new StoredRun();
        run.ReserveProposal();
        run.ExtraReadProbe.BeforeRead = () =>
        {
            if (run.ExtraReadProbe.ReadCount == 2)
            {
                File.Delete(StatePath(run.Root, run.RunId));
            }
        };
        run.EnqueueStatus(AgentWorkbenchRunState.BudgetExhausted);

        var snapshot = Assert.IsType<AgentWorkbenchSnapshot>(await run.Coordinator.LoadAsync(run.Key));

        Assert.Equal(AgentWorkbenchRunState.BudgetExhausted, snapshot.Run.RunState);
        AssertTimesUnknown(Assert.IsType<AgentRunLimitState>(run.Coordinator.GetLimitState(snapshot)));
        Assert.Null(run.Coordinator.LastLoadFailure);
        Assert.Equal(2, run.ExtraReadProbe.ReadCount);
        var warning = Assert.Single(run.Logger.Entries);
        Assert.Equal(LogLevel.Warning, warning.Level);
        Assert.Equal($"Could not read budget timing data for run {run.RunId} (Unreadable).", warning.Message);
    }

    [Fact]
    public async Task LoadAsync_ReservationCostIsNull_ReturnsUnknownTimesWithoutFailure()
    {
        using var run = new StoredRun();
        run.ReserveProposal();
        var statePath = StatePath(run.Root, run.RunId);
        run.ExtraReadProbe.BeforeRead = () =>
        {
            if (run.ExtraReadProbe.ReadCount != 2)
            {
                return;
            }

            var envelope = JsonNode.Parse(File.ReadAllText(statePath))!;
            var payload = envelope["payload"]!;
            payload["reservations"]![0]!["cost"] = null;
            envelope["sha256"] = AgentHash.Sha256(AgentRunStore.Canonicalize(JsonSerializer.SerializeToElement(payload)));
            File.WriteAllText(statePath, envelope.ToJsonString());
        };
        run.EnqueueStatus(AgentWorkbenchRunState.BudgetExhausted);

        var snapshot = Assert.IsType<AgentWorkbenchSnapshot>(await run.Coordinator.LoadAsync(run.Key));

        Assert.Equal(AgentWorkbenchRunState.BudgetExhausted, snapshot.Run.RunState);
        AssertTimesUnknown(Assert.IsType<AgentRunLimitState>(run.Coordinator.GetLimitState(snapshot)));
        Assert.Null(run.Coordinator.LastLoadFailure);
        Assert.Equal(2, run.ExtraReadProbe.ReadCount);
        Assert.Empty(run.Logger.Entries);
    }

    /// <summary>Preserves the existing settings error when the status read has no usable run file.</summary>
    [Fact]
    public async Task LoadAsync_RunFileMissingWithoutCachedSettings_ReturnsExistingFailure()
    {
        using var run = new StoredRun();
        run.ReserveProposal();
        File.Delete(StatePath(run.Root, run.RunId));
        run.EnqueueStatus(AgentWorkbenchRunState.BudgetExhausted);

        Assert.Null(await run.Coordinator.LoadAsync(run.Key));

        var failure = Assert.IsType<AgentCliFailure>(run.Coordinator.LastLoadFailure);
        Assert.Equal("Studio read the run status but could not read the run's stored settings, so nothing was guessed.", failure.Sentence);
        Assert.Equal(0, run.ExtraReadProbe.ReadCount);
    }

    private static void AssertTimesUnknown(AgentRunLimitState state)
    {
        Assert.Null(state.ObservationsRanOutAt);
        Assert.Null(state.ProposalsRanOutAt);
        Assert.Null(state.AcceptedRevisionsRanOutAt);
    }

    private sealed class StoredRun : IDisposable
    {
        private readonly ServiceProvider _services;
        private readonly AgentRunStore _store;
        private readonly ManualAgentTimeProvider _clock = new() { Zone = TimeZoneInfo.Utc };
        private readonly int _proposalLimit;
        private int _proposalsUsed;

        public StoredRun(int proposalLimit = 1)
        {
            _proposalLimit = proposalLimit;
            _clock.Advance(RunStartedAt - _clock.GetUtcNow());
            var services = new ServiceCollection();
            services.AddSingleton<TimeProvider>(_clock);
            services.AddStoreBackedAgentWorkbench(Root);
            services.AddSingleton<IAgentCliRunner>(Runner);
            services.AddSingleton(provider => new AgentRunStoreReader(
                Root, provider.GetRequiredService<IAgentRunRootProbe>(), _clock, retryCount: 0));
            _services = services.BuildServiceProvider();

            var probe = _services.GetRequiredService<IAgentRunRootProbe>();
            _store = new AgentRunStore(Root, probe, _clock, retryCount: 0);
            var initial = new AgentDeckRevision
            {
                RevisionId = Guid.NewGuid(),
                DeckHash = Guid.NewGuid().ToString("D"),
                IntentRevisionId = Guid.NewGuid(),
                CreatedAt = _clock.GetUtcNow()
            };
            var spec = new AgentRunSpec
            {
                RunId = RunId,
                Mode = AgentMode.Tune,
                InitialDeckHash = initial.DeckHash,
                Authorization = new()
                {
                    AuthorizedBy = AgentAuthority.User,
                    RunFamilyId = RunId,
                    Mode = AgentMode.Tune,
                    InputHash = initial.DeckHash,
                    KnowledgeSource = AgentProvider.ProductionCategories,
                    Budget = new()
                    {
                        Limits = new() { Observations = 1, Proposals = proposalLimit, AcceptedRevisions = 1, Duration = TimeSpan.FromMinutes(5) },
                        StartedAt = RunStartedAt,
                        Deadline = RunStartedAt.AddMinutes(5)
                    }
                }
            };
            Assert.Null(_store.Create(spec, initial).Error);

            _clock.Advance(TimeSpan.FromMinutes(1));
            RevisionTime = _clock.GetUtcNow();
            var revision = initial with
            {
                RevisionId = RevisionId,
                BaseRevisionId = initial.RevisionId,
                DeckHash = Guid.NewGuid().ToString("D"),
                CreatedAt = RevisionTime
            };
            Assert.Null(_store.Apply(Key, initial.RevisionId, revision).Error);

            Coordinator = new AgentWorkbenchCoordinator(
                _services.GetRequiredService<IAgentRunService>(),
                _services.GetRequiredService<IAgentObservationService>(),
                Preview,
                _services.GetRequiredService<IAgentExecutionPolicy>(),
                _services.GetRequiredService<AgentCliFailureJournal>(),
                _services.GetRequiredService<AgentWorkbenchReadStatus>(),
                _services.GetRequiredService<AgentCliInFlightRegistry>(),
                _clock,
                new AgentRunStoreReader(Root, ExtraReadProbe, _clock, retryCount: 0),
                Logger);
        }

        public string Root { get; } = Directory.CreateTempSubdirectory("deckflow-studio-limit-state-").FullName;
        public Guid RunId { get; } = Guid.NewGuid();
        public Guid RevisionId { get; } = Guid.NewGuid();
        public string Key => RunId.ToString();
        public DateTimeOffset RevisionTime { get; }
        public FakeAgentCliRunner Runner { get; } = new();
        public PreviewService Preview { get; } = new();
        public CountingRootProbe ExtraReadProbe { get; } = new();
        public FakeLogger<AgentWorkbenchCoordinator> Logger { get; } = new();
        public AgentWorkbenchCoordinator Coordinator { get; }

        public DateTimeOffset ReserveProposal()
        {
            _clock.Advance(TimeSpan.FromMinutes(1));
            var result = _store.Reserve(Key, AgentOperation.Preview);
            Assert.Null(result.Error);
            _proposalsUsed++;
            return _clock.GetUtcNow();
        }

        public void EnqueueStatus(AgentWorkbenchRunState state)
        {
            var reply = JsonNode.Parse(StatusReply(RunId, RevisionId))!;
            var status = reply["status"]!;
            status["state"] = state.ToString();
            var budget = status["budget"]!;
            budget["limits"]!["proposals"] = _proposalLimit;
            budget["used"]!["proposals"] = _proposalsUsed;
            budget["used"]!["acceptedRevisions"] = 1;
            budget["remaining"]!["proposals"] = _proposalLimit - _proposalsUsed;
            budget["remaining"]!["acceptedRevisions"] = 0;
            var exhausted = new JsonArray(JsonValue.Create(nameof(AgentBudget.AcceptedRevisions)));
            if (_proposalsUsed == _proposalLimit)
            {
                exhausted.Add(nameof(AgentBudget.Proposals));
            }

            budget["exhaustedCounters"] = exhausted;
            Runner.Enqueue(CliResult(AgentCliCompletion.Exited, 0, reply.ToJsonString()));
        }

        public AgentRunStatusSummary StatusSummary(AgentWorkbenchRunState state) =>
            new()
            {
                State = state,
                Deadline = RunStartedAt.AddMinutes(5),
                CurrentRevisionId = RevisionId,
                Budget = new()
                {
                    Observations = new() { Limit = 1, Remaining = 1 },
                    Proposals = new()
                    {
                        Limit = _proposalLimit,
                        Used = _proposalsUsed,
                        Remaining = _proposalLimit - _proposalsUsed,
                        Exhausted = _proposalsUsed == _proposalLimit
                    },
                    AcceptedRevisions = Counter(1)
                }
            };

        public void Dispose()
        {
            _services.Dispose();
            Directory.Delete(Root, recursive: true);
        }
    }

    private sealed class PreviewService : IAgentProposalService
    {
        public AgentRunStatusSummary? Status { get; set; }

        public Task<AgentWorkbenchResult<AgentProposalPreview>> PreviewAsync(AgentPreviewRequest request,
            AgentWorkbenchOperationContext context, CancellationToken cancellationToken = default)
        {
            Assert.True(AgentPreviewId.TryParse(new string('a', 64), out var previewId));
            var preview = new AgentProposalPreview
            {
                PreviewId = previewId,
                BaseRevisionId = request.ChangeSet.BaseRevisionId,
                CandidateRevisionId = Guid.NewGuid(),
                Evaluation = new() { Decision = AgentEvaluationDecision.Accepted, Reason = "Accepted." }
            };

            return Task.FromResult(AgentWorkbenchResult<AgentProposalPreview>.Succeeded(
                context.OperationId, preview, "Previewed changes.", Assert.IsType<AgentRunStatusSummary>(Status)));
        }

        public Task<AgentWorkbenchResult> ApplyAsync(Guid runId, AgentProposalViewToken view,
            AgentWorkbenchOperationContext context, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<AgentWorkbenchResult> RejectAsync(AgentRejectRequest request,
            AgentWorkbenchOperationContext context, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<AgentWorkbenchResult<AgentEvaluationResult>> RollbackAsync(AgentRollbackRequest request,
            AgentWorkbenchOperationContext context, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<AgentWorkbenchResult<AgentDeckRevision>> ImportAsync(AgentImportRequest request,
            AgentWorkbenchOperationContext context, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<AgentWorkbenchResult<AgentAnalyzeResult>> CompareAnalyzeAsync(Guid runId,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<AgentWorkbenchResult<AgentObservationResult>> CompareRevisionsAsync(Guid runId, Guid revisionId, Guid againstRevisionId,
            AgentWorkbenchOperationContext context, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<AgentWorkbenchResult<AgentRunOutcome>> FinishAsync(Guid runId,
            AgentWorkbenchOperationContext context, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class CountingRootProbe : IAgentRunRootProbe
    {
        public int ReadCount { get; private set; }
        public Action? BeforeRead { get; set; }

        public AgentRunRootVolume GetVolume(string fullPath)
        {
            ReadCount++;
            BeforeRead?.Invoke();
            return AgentRunRootVolume.LocalFixedNtfs;
        }
    }

    private static AgentRunStatusSummary Status(int observations, int proposals, int revisions) => new()
    {
        State = AgentWorkbenchRunState.Active,
        Deadline = Deadline,
        CurrentRevisionId = Guid.NewGuid(),
        Budget = new() { Observations = Counter(observations), Proposals = Counter(proposals), AcceptedRevisions = Counter(revisions) }
    };

    private static AgentBudgetCounterSnapshot Counter(int limit) =>
        new() { Limit = limit, Used = Math.Min(limit, 1), Remaining = Math.Max(limit - 1, 0), Exhausted = limit <= 1 };

    private static AgentRunLimitState Evaluate(AgentRunStatusSummary status, DateTimeOffset? now = null,
        TimeZoneInfo? zone = null, bool preview = false)
    {
        var clock = new ManualAgentTimeProvider { Zone = zone ?? TimeZoneInfo.Utc };
        clock.Advance((now ?? Deadline.AddTicks(-1)) - clock.GetUtcNow());
        return new AgentRunLimitState(status, clock.GetUtcNow(), clock.LocalTimeZone, preview);
    }
}
