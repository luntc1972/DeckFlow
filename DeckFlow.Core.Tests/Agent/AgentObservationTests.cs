using DeckFlow.CLI.Agent;
using DeckFlow.CLI.AgentTools;
using DeckFlow.CLI.AgentTools.Dto;
using DeckFlow.Core.Agent;
using DeckFlow.Web.Services.Discovery;
using Xunit;

namespace DeckFlow.Core.Tests.Agent;

public sealed class AgentObservationTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    private readonly ManualTimeProvider _clock = new();
    private readonly string _runId = Guid.NewGuid().ToString("D");

    [Fact]
    public async Task Observe_ProdFailureInFirstProcess_HealthPersists()
    {
        var first = CreateRun(AgentProvider.ProductionCategories);
        var failed = Session(first, (invocation, _) => Envelope(invocation) with
        {
            Ok = false,
            Error = new AgentToolError("knowledge-unavailable", "KeyRejectedOrDark"),
        });
        var unavailable = await failed.ObserveCommanderCategoriesAsync(AgentKnowledgeSource.Prod, "Atraxa");
        Assert.Equal(AgentEvidenceStatus.Unavailable, unavailable.Value!.Status);

        var reopened = NewStore();
        var second = Session(reopened, (invocation, _) => Envelope(invocation, EmptyCategories()));
        var recovered = await second.ObserveCommanderCategoriesAsync(AgentKnowledgeSource.Prod, "Atraxa");
        var evidence = recovered.Value!;
        Assert.Equal(AgentEvidenceStatus.NoData, evidence.Status);
        Assert.Contains(evidence.Warnings, warning => warning.Contains("knowledge-unavailable: KeyRejectedOrDark", StringComparison.Ordinal));
        var health = Assert.Single(reopened.Open(_runId).Value!.ObservationHealth);
        Assert.Equal(AgentEvidenceStatus.Unavailable, health.Status);
        Assert.Equal(AgentProvider.ProductionCategories, health.Source);
    }

    [Fact]
    public async Task Observe_Empty200_IsKnownEmpty()
    {
        var store = CreateRun();
        var session = Session(store, (invocation, _) => Envelope(invocation, EmptyCategories()));
        var result = await session.ObserveCommanderCategoriesAsync(AgentKnowledgeSource.Local, "Atraxa");
        var evidence = result.Value!;
        Assert.Equal(AgentEvidenceStatus.NoData, evidence.Status);
        Assert.Equal(AgentEvidenceCompleteness.Complete, evidence.Completeness);
        Assert.True(evidence.CanAssessRequiredGoal());
        Assert.Empty(evidence.Result!.Rows);
        var state = store.Open(_runId).Value!;
        Assert.Empty(state.ObservationHealth);
        var evidenceHash = Assert.Single(state.ObservationCache).Value;
        var persisted = store.ReadBlob(_runId, evidenceHash).Value;
        Assert.False(persisted.TryGetProperty("packet", out _));
        Assert.DoesNotContain("standalone prompt", persisted.GetRawText());
    }

    [Fact]
    public async Task Observe_Truncated_RequiredGoalUnknown()
    {
        var store = CreateRun();
        var session = Session(store, (invocation, _) => Envelope(invocation,
            new DiscoverData(["Atraxa"], [], "draw", "q", [], 30, new Dictionary<string, int>(), true)));
        var result = await session.ObserveDiscoverAsync(AgentKnowledgeSource.Local, new CardDiscoveryRequest
        {
            CommanderNames = ["Atraxa"],
            RoleKey = "draw",
        });
        var evidence = result.Value!;
        Assert.Equal(AgentEvidenceStatus.Partial, evidence.Status);
        Assert.Equal(AgentEvidenceCompleteness.Partial, evidence.Completeness);
        Assert.False(evidence.CanAssessRequiredGoal());
        Assert.NotEmpty(evidence.Warnings);
        Assert.Equal(AgentEvidenceStatus.Partial, Assert.Single(store.Open(_runId).Value!.ObservationHealth).Status);
    }

    [Fact]
    public async Task Observe_ChangedSource_NoSilentFallback()
    {
        var store = CreateRun(AgentProvider.ProductionCategories);
        var calls = 0;
        var session = Session(store, (invocation, _) =>
        {
            calls++;
            Assert.Equal(AgentKnowledgeSource.Prod, invocation.KnowledgeSource);
            return Envelope(invocation) with { Ok = false, Error = new AgentToolError("knowledge-unavailable", "offline") };
        });
        Assert.Equal(AgentEvidenceStatus.Unavailable,
            (await session.ObserveCommanderCategoriesAsync(AgentKnowledgeSource.Prod, "Atraxa")).Value!.Status);
        Assert.Equal(AgentErrorCode.ObservationSourceMismatch,
            (await session.ObserveCommanderCategoriesAsync(AgentKnowledgeSource.Local, "Atraxa")).Error);

        var changed = Session(NewStore(), (_, _) => throw new InvalidOperationException("Unexpected provider call."),
            endpoint: "https://changed.example.invalid");
        Assert.Equal(AgentErrorCode.ObservationSourceMismatch,
            (await changed.ObserveCommanderCategoriesAsync(AgentKnowledgeSource.Prod, "Atraxa")).Error);
        Assert.Equal(1, calls);
        Assert.Single(store.Open(_runId).Value!.Reservations);
    }

    [Fact]
    public async Task Observe_CachedEvidence_ChargedAndNotIndependent()
    {
        var store = CreateRun(observations: 2);
        var calls = 0;
        var session = Session(store, (invocation, _) =>
        {
            calls++;
            return Envelope(invocation, EmptyCategories());
        });
        var observed = (await session.ObserveCommanderCategoriesAsync(AgentKnowledgeSource.Local, "Atraxa")).Value!;

        var reopened = NewStore();
        var second = Session(reopened, (_, _) => throw new InvalidOperationException("Unexpected provider call."));
        var reused = (await second.ObserveCommanderCategoriesAsync(AgentKnowledgeSource.Local, " Atraxa ")).Value!;
        Assert.Null(observed.ReusedEvidenceId);
        Assert.Equal(observed.EvidenceId, reused.ReusedEvidenceId);
        Assert.NotEqual(observed.EvidenceId, reused.EvidenceId);
        Assert.Equal(observed.ObservedAt, reused.ObservedAt);
        Assert.Equal(1, calls);
        Assert.Equal(2, reopened.Open(_runId).Value!.GetChargedCost().Observations);
        Assert.Equal(AgentErrorCode.BudgetExhausted,
            (await second.ObserveCommanderCategoriesAsync(AgentKnowledgeSource.Local, "Atraxa")).Error);
    }

    [Fact]
    public async Task Observe_ProviderTimeout_ReservationPersisted()
    {
        var store = CreateRun(AgentProvider.ProductionCategories);
        var session = Session(store, (_, _) =>
        {
            var pending = Assert.Single(NewStore().Open(_runId).Value!.Reservations);
            Assert.Equal(AgentReservationStatus.Pending, pending.Status);
            throw new TimeoutException("Provider timed out.");
        });
        var result = await session.ObserveCommanderCategoriesAsync(AgentKnowledgeSource.Prod, "Atraxa");
        Assert.Equal(AgentErrorCode.ObservationTimedOut, result.Error);
        var state = NewStore().Open(_runId).Value!;
        Assert.Equal(AgentReservationStatus.Failed, Assert.Single(state.Reservations).Status);
        Assert.Equal(1, state.GetChargedCost().Observations);
        Assert.Equal(AgentEvidenceStatus.Unavailable, Assert.Single(state.ObservationHealth).Status);
    }

    [Fact]
    public async Task Observe_HostFailure_EnvironmentRestored()
    {
        var store = CreateRun();
        var variables = new[]
        {
            "MTG_DATA_DIR", "DECKFLOW_DATABASE_PROVIDER", "DECKFLOW_DATABASE_CONNECTION_STRING",
            "DECKFLOW_DECK_MODULES_LEGALITY_LOOKUP",
        };
        var previous = variables.ToDictionary(name => name, Environment.GetEnvironmentVariable);
        try
        {
            foreach (var name in variables.Take(3))
            {
                Environment.SetEnvironmentVariable(name, "before-observation");
            }

            var runner = new AgentToolRunner(_ =>
            {
                foreach (var name in variables.Take(3))
                {
                    Environment.SetEnvironmentVariable(name, "while-observing");
                }

                throw new InvalidOperationException("Host failed during construction.");
            }, (_, _) => Task.CompletedTask, _ => null, TextWriter.Null, TextWriter.Null);
            var session = new AgentObservationSession(store, _runId, _root, _root, _clock,
                _ => null, (invocation, tool, _, token) => runner.RunStructuredAsync(invocation, tool, token));
            var result = await session.ObserveCommanderCategoriesAsync(AgentKnowledgeSource.Local, "Atraxa");
            Assert.Equal(AgentErrorCode.ObservationFailed, result.Error);
            foreach (var name in variables.Take(3))
            {
                Assert.Equal("before-observation", Environment.GetEnvironmentVariable(name));
            }
        }
        finally
        {
            foreach (var variable in previous)
            {
                Environment.SetEnvironmentVariable(variable.Key, variable.Value);
            }
        }
    }

    [Fact]
    public async Task Observe_DeadlineAfterStart_NoNewWork()
    {
        var store = CreateRun();
        var calls = 0;
        var deadlineCancelledToken = false;
        var session = Session(store, (_, token) =>
        {
            calls++;
            _clock.Advance(TimeSpan.FromMinutes(1));
            deadlineCancelledToken = token.IsCancellationRequested;
            token.ThrowIfCancellationRequested();
            throw new InvalidOperationException("Expected cancellation.");
        });
        var first = await session.ObserveCommanderCategoriesAsync(AgentKnowledgeSource.Local, "Atraxa");
        Assert.Equal(AgentErrorCode.DeadlineExpired, first.Error);
        Assert.Equal(AgentEvidenceStatus.BudgetExpired, first.Value!.Status);
        Assert.True(deadlineCancelledToken);
        var next = await session.ObserveCommanderCategoriesAsync(AgentKnowledgeSource.Local, "Atraxa");
        Assert.Equal(AgentErrorCode.DeadlineExpired, next.Error);
        Assert.Equal(1, calls);
        Assert.Equal(AgentReservationStatus.Failed, Assert.Single(NewStore().Open(_runId).Value!.Reservations).Status);
    }

    /// <summary>Removes the private temporary run directory.</summary>
    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private AgentObservationSession Session(
        AgentRunStore store,
        Func<AgentToolInvocation, CancellationToken, AgentToolEnvelope> execute,
        string endpoint = "https://test.example.invalid") =>
        new(store, _runId, _root, _root, _clock,
            name => name == "DECKFLOW_AGENT_API_URL" ? endpoint : null,
            (invocation, _, _, token) => Task.FromResult(execute(invocation, token)));

    private AgentRunStore CreateRun(AgentProvider source = AgentProvider.Local, int observations = 4)
    {
        var id = Guid.Parse(_runId);
        var revision = new AgentDeckRevision
        {
            RevisionId = Guid.NewGuid(),
            DeckHash = "initial-deck",
            IntentRevisionId = Guid.NewGuid(),
            CreatedAt = _clock.GetUtcNow(),
        };
        var spec = new AgentRunSpec
        {
            RunId = id,
            InitialDeckHash = revision.DeckHash,
            Authorization = new AgentRunAuthorization
            {
                AuthorizedBy = AgentAuthority.User,
                RunFamilyId = id,
                InputHash = revision.DeckHash,
                KnowledgeSource = source,
                Providers =
                [
                    new AgentProviderPermission { Provider = AgentProvider.ProductionCategories, AllowedData = [AgentProviderData.CommanderName] },
                    new AgentProviderPermission { Provider = AgentProvider.Scryfall, AllowedData = [AgentProviderData.CommanderName] },
                ],
                Budget = new AgentBudgetSeal
                {
                    Limits = new AgentBudget { Observations = observations, Proposals = 1, AcceptedRevisions = 1, Duration = TimeSpan.FromMinutes(1) },
                    StartedAt = _clock.GetUtcNow(),
                    Deadline = _clock.GetUtcNow().AddMinutes(1),
                },
            },
        };
        var store = NewStore();
        Assert.Null(store.Create(spec, revision).Error);
        return store;
    }

    private AgentRunStore NewStore() => new(_root, new LocalNtfsProbe(), _clock);

    private static CommanderCategoriesData EmptyCategories() => new("Atraxa", [], [], 0,
        new CardDeckTotalsData(0, new Dictionary<string, int>()));

    private static AgentToolEnvelope Envelope(AgentToolInvocation invocation, object? data = null) => new()
    {
        Tool = invocation.Tool,
        KnowledgeSource = invocation.KnowledgeSource.ToString().ToLowerInvariant(),
        Ok = true,
        Data = data,
        Packet = "standalone prompt",
    };

    private sealed class LocalNtfsProbe : IAgentRunRootProbe
    {
        public AgentRunRootVolume GetVolume(string fullPath) => AgentRunRootVolume.LocalFixedNtfs;
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        private ManualTimer? _timer;

        public override DateTimeOffset GetUtcNow() => _now;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            _timer = new ManualTimer(callback, state, _now + dueTime);
            return _timer;
        }

        public void Advance(TimeSpan elapsed)
        {
            _now += elapsed;
            _timer?.FireIfDue(_now);
        }

        private sealed class ManualTimer(TimerCallback callback, object? state, DateTimeOffset due) : ITimer
        {
            private bool _disposed;

            public bool Change(TimeSpan dueTime, TimeSpan period) => throw new NotSupportedException();

            public void FireIfDue(DateTimeOffset now)
            {
                if (!_disposed && now >= due)
                {
                    _disposed = true;
                    callback(state);
                }
            }

            public void Dispose() => _disposed = true;

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }
}
