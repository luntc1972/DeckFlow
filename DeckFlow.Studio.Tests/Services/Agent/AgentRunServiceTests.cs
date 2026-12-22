using Bunit;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.Pages;
using DeckFlow.Studio.Services;
using DeckFlow.Studio.Services.Agent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DeckFlow.Studio.Tests.Services.Agent;

/// <summary>Exercises the registered run service against an isolated run store.</summary>
public sealed class AgentRunServiceTests : BunitContext, IDisposable
{
    private static readonly DateTimeOffset RunStartedAt = new(2026, 12, 11, 16, 0, 0, TimeSpan.Zero);
    private static readonly TimeProvider RunClock = new FakeSuppressionTimeProvider(RunStartedAt);
    private readonly string _root = Directory.CreateTempSubdirectory("deckflow-studio-runs-").FullName;

    /// <summary>Registers the fixed clock for each test context.</summary>
    public AgentRunServiceTests()
    {
        Services.AddSingleton(RunClock);
    }

    /// <summary>Checks that a run written by the store appears in the real Workbench library.</summary>
    [Fact]
    public void LibraryListsRunWrittenByStore()
    {
        Services.AddStoreBackedAgentWorkbench(_root);
        Services.AddScoped<NavRailState>();
        var runId = CreateRun(AgentMode.Tune);

        var page = Render<AgentWorkbench>();

        Assert.Single(page.FindAll($"a[href='agent-workbench?run={runId}']"));
        Assert.DoesNotContain("Sample data", page.Markup);
    }

    /// <summary>Checks that filtering by mode returns only matching runs.</summary>
    [Fact]
    public async Task ListRunsAsync_FilterByMode_ExcludesOtherModes()
    {
        Services.AddStoreBackedAgentWorkbench(_root);
        CreateRun(AgentMode.Tune);
        var trimId = CreateRun(AgentMode.Trim);

        var result = await RunService.ListRunsAsync(new() { Mode = AgentMode.Trim });

        Assert.Equal(AgentWorkbenchOutcome.Succeeded, result.Outcome);
        Assert.NotNull(result.Value);
        Assert.Equal(trimId, Assert.Single(result.Value).RunId);
    }

    /// <summary>Checks that no member triggers the coordinator's sample-data fallback.</summary>
    [Fact]
    public async Task Members_NeverReturnNotConnected()
    {
        Services.AddStoreBackedAgentWorkbench(_root);
        var service = RunService;
        var runId = Guid.NewGuid();

        Assert.NotEqual(AgentWorkbenchOutcome.NotConnected, (await service.DraftRunSpecAsync(DraftRequest())).Outcome);
        Assert.NotEqual(AgentWorkbenchOutcome.NotConnected, (await service.InitializeAsync(InitializeRequest(), CreateContext())).Outcome);
        Assert.NotEqual(AgentWorkbenchOutcome.NotConnected, (await service.GetStatusAsync(runId)).Outcome);
        Assert.NotEqual(AgentWorkbenchOutcome.NotConnected, (await service.GetRevisionHistoryAsync(runId)).Outcome);
        Assert.NotEqual(AgentWorkbenchOutcome.NotConnected, (await service.GetRevisionAsync(runId, Guid.NewGuid())).Outcome);

        var listing = await service.ListRunsAsync(new());
        Assert.Equal(AgentWorkbenchOutcome.Succeeded, listing.Outcome);
        Assert.NotNull(listing.Value);
        Assert.Empty(listing.Value);
    }

    /// <summary>Checks both the matching and empty results of a state filter.</summary>
    [Fact]
    public async Task ListRunsAsync_FilterByState_ExcludesOtherStates()
    {
        Services.AddStoreBackedAgentWorkbench(_root);
        var tuneId = CreateRun(AgentMode.Tune);
        var trimId = CreateRun(AgentMode.Trim);

        var finalized = await RunService.ListRunsAsync(new() { State = AgentWorkbenchRunState.Finalized });
        var active = await RunService.ListRunsAsync(new() { State = AgentWorkbenchRunState.Active });

        Assert.Equal(AgentWorkbenchOutcome.Succeeded, finalized.Outcome);
        Assert.NotNull(finalized.Value);
        Assert.Empty(finalized.Value);
        Assert.Equal(AgentWorkbenchOutcome.Succeeded, active.Outcome);
        Assert.NotNull(active.Value);
        Assert.Equal(new[] { tuneId, trimId }.Order(), active.Value.Select(run => run.RunId).Order());
    }

    /// <summary>Checks the user-facing failure for rejected and unreadable run roots.</summary>
    [Theory]
    [InlineData(true, AgentRunReadStatus.RunRootRejected)]
    [InlineData(false, AgentRunReadStatus.Unreadable)]
    public async Task ListRunsAsync_ReaderNotOk_ReturnsExecutionFailureWithRunFolderUnreadable(
        bool useRelativeRoot, AgentRunReadStatus expectedStatus)
    {
        if (!useRelativeRoot)
        {
            File.WriteAllText(Path.Combine(_root, "agent-runs"), string.Empty);
        }

        Services.AddStoreBackedAgentWorkbench(useRelativeRoot ? "relative-root" : _root);
        Assert.Equal(expectedStatus, Services.GetRequiredService<AgentRunStoreReader>().ListRuns().Status);

        var result = await RunService.ListRunsAsync(new());

        Assert.Equal(AgentWorkbenchOutcome.ExecutionFailure, result.Outcome);
        Assert.Equal(AgentWorkbenchMessages.RunFolderUnreadable, result.Message);
    }

    /// <summary>Checks that a skipped folder is logged without failing the listing.</summary>
    [Fact]
    public async Task ListRunsAsync_SkippedFolder_LogsReasonAtInformation()
    {
        var runsDirectory = Path.Combine(_root, "agent-runs");
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(runsDirectory);
        }
        else
        {
            Directory.CreateDirectory(runsDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        Directory.CreateDirectory(Path.Combine(runsDirectory, "notes"));
        var loggerProvider = new CapturingLoggerProvider();
        Services.AddStoreBackedAgentWorkbench(_root);
        Services.AddLogging(logging => logging.AddProvider(loggerProvider));

        var result = await RunService.ListRunsAsync(new());

        Assert.Equal(AgentWorkbenchOutcome.Succeeded, result.Outcome);
        var entry = Assert.Single(loggerProvider.Logger.Entries, entry => entry.Level == LogLevel.Information);
        Assert.Equal("Skipped run folder notes: not a run folder name", entry.Message);
    }

    /// <summary>Checks that drafting remains unavailable during the phase.</summary>
    [Fact]
    public async Task DraftRunSpecAsync_Always_ReturnsNotAvailableYet()
    {
        Services.AddStoreBackedAgentWorkbench(_root);

        var result = await RunService.DraftRunSpecAsync(DraftRequest());

        Assert.Equal(AgentWorkbenchOutcome.ExecutionFailure, result.Outcome);
        Assert.Equal(AgentWorkbenchMessages.NotAvailableYet, result.Message);
        Assert.NotEqual(Guid.Empty, result.OperationId);
    }

    /// <summary>Checks that initialization remains unavailable and preserves the operation ID.</summary>
    [Fact]
    public async Task InitializeAsync_Always_ReturnsNotAvailableYetWithContextOperationId()
    {
        Services.AddStoreBackedAgentWorkbench(_root);
        var context = CreateContext();

        var result = await RunService.InitializeAsync(InitializeRequest(), context);

        Assert.Equal(AgentWorkbenchOutcome.ExecutionFailure, result.Outcome);
        Assert.Equal(AgentWorkbenchMessages.NotAvailableYet, result.Message);
        Assert.Equal(context.OperationId, result.OperationId);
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

    private IAgentRunService RunService => Services.GetRequiredService<IAgentRunService>();

    private Guid CreateRun(AgentMode mode)
    {
        var store = new AgentRunStore(_root, Services.GetRequiredService<IAgentRunRootProbe>(),
            RunClock, retryCount: 0);
        var runId = Guid.NewGuid();
        var initial = new AgentDeckRevision
        {
            RevisionId = Guid.NewGuid(),
            DeckHash = Guid.NewGuid().ToString("D"),
            IntentRevisionId = Guid.NewGuid(),
            CreatedAt = RunStartedAt,
        };
        var spec = new AgentRunSpec
        {
            RunId = runId,
            Mode = mode,
            InitialDeckHash = initial.DeckHash,
            Authorization = new AgentRunAuthorization
            {
                AuthorizedBy = AgentAuthority.User,
                RunFamilyId = runId,
                Mode = mode,
                InputHash = initial.DeckHash,
                Budget = new AgentBudgetSeal
                {
                    Limits = new AgentBudget { Observations = 1, Proposals = 1, AcceptedRevisions = 1, Duration = TimeSpan.FromMinutes(5) },
                    StartedAt = RunStartedAt,
                    Deadline = RunStartedAt.AddMinutes(5),
                },
            },
        };
        Assert.Null(store.Create(spec, initial).Error);
        return runId;
    }

    private static AgentDraftRunSpecRequest DraftRequest() => new()
    {
        SourceKind = AgentDraftDeckSourceKind.DecklistText,
        Source = "1 Sol Ring",
    };

    private static AgentInitializeRunRequest InitializeRequest()
    {
        var commanderId = Guid.NewGuid();
        return new()
        {
            Spec = new()
            {
                SchemaVersion = 1,
                Mode = AgentMode.Tune,
                Commanders = [new() { CardId = commanderId, Slot = 1 }],
                InitialDeck = [new() { CardId = commanderId, Zone = AgentZone.CommandZone, Quantity = 1 }],
                KnowledgeSource = AgentProvider.Local,
                CanonicalCards = new Dictionary<Guid, AgentWorkbenchCardIdentity>
                {
                    [commanderId] = new() { Name = "Commander" },
                },
            },
            Budget = new AgentBudget(),
        };
    }

    private static AgentWorkbenchOperationContext CreateContext() => new()
    {
        OperationId = Guid.NewGuid(),
        Caller = AgentWorkbenchCaller.Owner,
    };
}
