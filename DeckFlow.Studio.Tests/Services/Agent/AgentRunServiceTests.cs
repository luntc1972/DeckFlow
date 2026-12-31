using System.Text;
using Bunit;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.Pages;
using DeckFlow.Studio.Services;
using DeckFlow.Studio.Services.Agent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using AgentRunSummary = DeckFlow.Studio.Models.Agent.AgentRunSummary;

namespace DeckFlow.Studio.Tests.Services.Agent;

/// <summary>Exercises the registered run service against an isolated run store.</summary>
public sealed class AgentRunServiceTests : BunitContext, IDisposable
{
    internal static readonly DateTimeOffset RunStartedAt = new(2026, 12, 11, 16, 0, 0, TimeSpan.Zero);
    internal static readonly TimeProvider RunClock = new FakeSuppressionTimeProvider(RunStartedAt);
    private readonly string _root = Directory.CreateTempSubdirectory("deckflow-studio-runs-").FullName;

    /// <summary>Registers the fixed clock for each test context.</summary>
    public AgentRunServiceTests()
    {
        JSInterop.SetupWorkbenchJs();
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

    /// <summary>Reports that initialization did not start when the CLI already has an initialization in flight.</summary>
    [Fact]
    public async Task InitializeAsync_AlreadyRunning_ReportsNotCreated()
    {
        var runner = RegisterRunner();
        runner.Enqueue(CliResult(AgentCliCompletion.AlreadyRunning));

        var result = await RunService.InitializeAsync(InitializeRequest(), CreateContext());

        Assert.Equal(AgentRunInitializationKind.NotCreated, result.Kind);
        Assert.Equal(AgentWorkbenchOutcome.Rejected, result.Outcome);
        Assert.Null(result.RunId);
        Assert.Equal("Another run is being created. Try again when it finishes.", result.Message);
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
    public async Task Members_StoreBackedService_NeverReturnNotConnected()
    {
        Services.AddStoreBackedAgentWorkbench(_root);
        var runner = new FakeAgentCliRunner();
        runner.Enqueue(CliResult(AgentCliCompletion.TimedOut));
        runner.Enqueue(CliResult(AgentCliCompletion.TimedOut));
        Services.AddSingleton<IAgentCliRunner>(runner);
        var service = RunService;
        var runId = Guid.NewGuid();

        Assert.NotEqual(AgentWorkbenchOutcome.NotConnected, (await service.DraftRunSpecAsync(DraftRequest())).Outcome);
        var init = await service.InitializeAsync(InitializeRequest(Guid.Empty), CreateContext());
        Assert.Equal(AgentRunInitializationKind.NotCreated, init.Kind);
        Assert.Equal(AgentWorkbenchOutcome.MalformedInput, init.Outcome);
        Assert.NotEqual(AgentWorkbenchOutcome.NotConnected, (await service.GetStatusAsync(runId)).Outcome);
        Assert.NotEqual(AgentWorkbenchOutcome.NotConnected, (await service.GetRevisionHistoryAsync(runId)).Outcome);
        Assert.NotEqual(AgentWorkbenchOutcome.NotConnected, (await service.GetRevisionAsync(runId, Guid.NewGuid())).Outcome);

        var listing = await service.ListRunsAsync(new());
        Assert.Equal(AgentWorkbenchOutcome.Succeeded, listing.Outcome);
        Assert.NotNull(listing.Value);
        Assert.Empty(listing.Value);
    }

    /// <summary>Refuses run initialization by a non-owner caller without creating a temporary folder or invoking the CLI.</summary>
    [Fact]
    public async Task InitializeAsync_NonOwnerCaller_ReturnsMalformedInputAndStartsNoProcess()
    {
        var runner = RegisterRunner();
        var context = CreateContext() with { Caller = AgentWorkbenchCaller.Model };
        runner.Enqueue(CliResult(AgentCliCompletion.AlreadyRunning));

        var result = await InitializeWithoutTempFolderAsync(InitializeRequest(), context);

        Assert.Empty(runner.Invocations);
        Assert.Equal(AgentRunInitializationKind.NotCreated, result.Kind);
        Assert.Equal(AgentWorkbenchOutcome.MalformedInput, result.Outcome);
        Assert.Equal("Run initialization requires the owner caller.", result.Message);
    }

    /// <summary>Refuses run initialization with an empty operation ID without creating a temporary folder or invoking the CLI.</summary>
    [Fact]
    public async Task InitializeAsync_EmptyOperationId_ReturnsMalformedInputAndStartsNoProcess()
    {
        var runner = RegisterRunner();
        var context = CreateContext() with { OperationId = Guid.Empty };

        var result = await InitializeWithoutTempFolderAsync(InitializeRequest(), context);

        Assert.Equal(AgentRunInitializationKind.NotCreated, result.Kind);
        Assert.Equal(AgentWorkbenchOutcome.MalformedInput, result.Outcome);
        Assert.Equal("Operation ID must be nonempty.", result.Message);
        Assert.Empty(runner.Invocations);
    }

    /// <summary>Reports a malformed initialization request before checking whether the caller is the owner.</summary>
    [Fact]
    public async Task InitializeAsync_NonOwnerCallerWithMalformedRequest_ReportsTheRequestProblem()
    {
        var runner = RegisterRunner();
        var context = CreateContext() with { Caller = AgentWorkbenchCaller.Model };

        var result = await RunService.InitializeAsync(InitializeRequest(Guid.Empty), context);

        Assert.Equal(AgentWorkbenchOutcome.MalformedInput, result.Outcome);
        Assert.Equal("Run ID must be nonempty.", result.Message);
        Assert.Empty(runner.Invocations);
    }

    /// <summary>Refuses a malformed initialization request before creating a temporary folder.</summary>
    [Fact]
    public async Task InitializeAsync_MalformedRequest_CreatesNoTempFolder()
    {
        var runner = RegisterRunner();

        var result = await InitializeWithoutTempFolderAsync(InitializeRequest(Guid.Empty), CreateContext());

        Assert.Equal(AgentWorkbenchOutcome.MalformedInput, result.Outcome);
        Assert.Equal("Run ID must be nonempty.", result.Message);
        Assert.Empty(runner.Invocations);
    }

    /// <summary>Reports a malformed initialization request before validating the operation ID.</summary>
    [Fact]
    public async Task InitializeAsync_EmptyOperationIdWithMalformedRequest_ReportsTheRequestProblem()
    {
        RegisterRunner();
        var context = CreateContext() with { OperationId = Guid.Empty };

        var result = await RunService.InitializeAsync(InitializeRequest(Guid.Empty), context);

        Assert.Equal(AgentWorkbenchOutcome.MalformedInput, result.Outcome);
        Assert.Equal("Run ID must be nonempty.", result.Message);
    }

    /// <summary>Reports an empty operation ID before checking whether the caller is the owner.</summary>
    [Fact]
    public async Task InitializeAsync_NonOwnerCallerWithEmptyOperationId_ReportsTheOperationIdProblem()
    {
        RegisterRunner();
        var context = CreateContext() with { OperationId = Guid.Empty, Caller = AgentWorkbenchCaller.Model };

        var result = await RunService.InitializeAsync(InitializeRequest(), context);

        Assert.Equal(AgentWorkbenchOutcome.MalformedInput, result.Outcome);
        Assert.Equal("Operation ID must be nonempty.", result.Message);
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

        var logs = new CapturingLoggerProvider();
        Services.AddLogging(logging => logging.AddProvider(logs));
        Services.AddStoreBackedAgentWorkbench(useRelativeRoot ? "relative-root" : _root);
        Assert.Equal(expectedStatus, Services.GetRequiredService<AgentRunStoreReader>().ListRuns().Status);

        var result = await RunService.ListRunsAsync(new());

        Assert.Equal(AgentWorkbenchOutcome.ExecutionFailure, result.Outcome);
        Assert.Equal(AgentWorkbenchMessages.RunFolderUnreadable, result.Message);
        var warning = Assert.Single(logs.Logger.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Equal($"Run listing failed with read status {expectedStatus} (correlation {result.OperationId}).", warning.Message);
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

    /// <summary>Rejects an empty run ID before starting a CLI call.</summary>
    [Fact]
    public async Task GetStatusAsync_EmptyRunId_ReturnsMalformedInput()
    {
        var runner = RegisterRunner();

        var result = await RunService.GetStatusAsync(Guid.Empty);

        Assert.Equal(AgentWorkbenchOutcome.MalformedInput, result.Outcome);
        Assert.Empty(runner.Invocations);
    }

    /// <summary>Combines CLI data with the settings sealed into the stored run.</summary>
    [Fact]
    public async Task GetStatusAsync_SuccessfulEnvelopeAndStoredRun_ReturnsCombinedStatus()
    {
        var runner = RegisterRunner();
        var (runId, revisionId) = WriteRun(_root, Services, AgentMode.Tune, AgentPoolMode.AllLegal);
        runner.Enqueue(CliResult(AgentCliCompletion.Exited, 0, StatusReply(runId, revisionId)));

        var result = await RunService.GetStatusAsync(runId);

        Assert.Equal(AgentWorkbenchOutcome.Succeeded, result.Outcome);
        Assert.Equal(1, result.SchemaVersion);
        var status = Assert.IsType<AgentRunStatus>(result.Value);
        Assert.Equal(AgentWorkbenchRunState.Finalized, status.Status.State);
        Assert.Equal(revisionId, status.DecklistRevisionId);
        Assert.Equal("Island", Assert.Single(status.Decklist).Name);
        Assert.Equal(AgentPoolMode.AllLegal, status.Pool);
        Assert.Equal(AgentProvider.ProductionCategories, status.KnowledgeSource);
        var invocation = Assert.Single(runner.Invocations);
        Assert.Equal(new[] { "agent", "status", runId.ToString("D") }, invocation.Arguments);
        Assert.Equal(result.OperationId, invocation.OperationId);
    }

    /// <summary>Surfaces the Studio rejection and the status block without exposing the CLI path in the message.</summary>
    [Fact]
    public async Task GetStatusAsync_StateMissingWithStatus_ReturnsSanitizedJournaledRejection()
    {
        var loggerProvider = new CapturingLoggerProvider();
        var runner = RegisterRunner(loggerProvider);
        var runId = Guid.NewGuid();
        var revisionId = Guid.NewGuid();
        const string error = """{"code":"StateMissing","message":"Missing C:\\private\\state.json"}""";
        runner.Enqueue(CliResult(AgentCliCompletion.Exited, 4, StatusReply(runId, revisionId, ok: false, error: error)));

        var result = await RunService.GetStatusAsync(runId);

        Assert.Equal(AgentWorkbenchOutcome.Rejected, result.Outcome);
        Assert.Equal(AgentErrorCode.StateMissing, result.ErrorCode);
        Assert.Equal("The saved agent run state is missing.", result.Message);
        Assert.Equal(1, result.SchemaVersion);
        Assert.Equal(revisionId, result.Status?.CurrentRevisionId);
        var failure = Assert.IsType<AgentCliFailure>(Journal.Find(result.OperationId));
        Assert.Equal("StateMissing", failure.CliErrorCode);
        Assert.DoesNotContain("private", string.Join(" ", failure.Details.Select(detail => detail.Value)));
        Assert.Single(loggerProvider.Logger.Entries, entry => entry.Level == LogLevel.Warning);
    }

    /// <summary>Reports both the received schema and the CLI that supplied it.</summary>
    [Fact]
    public async Task GetStatusAsync_UnsupportedEnvelopeSchema_ReturnsExecutionFailureWithCliPath()
    {
        var runner = RegisterRunner();
        var runId = Guid.NewGuid();
        var reply = CliResult(AgentCliCompletion.Exited, 0, StatusReply(runId, Guid.NewGuid(), schemaVersion: 2));
        runner.Enqueue(reply);

        var result = await RunService.GetStatusAsync(runId);

        Assert.Equal(AgentWorkbenchOutcome.ExecutionFailure, result.Outcome);
        Assert.Contains("expected envelope schema version 1 and received 2", result.Message);
        Assert.Contains(reply.CliPath, result.Message);
    }

    /// <summary>Reports a success envelope with invalid status data as a journaled failure.</summary>
    [Fact]
    public async Task GetStatusAsync_InvalidStatusData_ReturnsExecutionFailureWithDiagnostic()
    {
        var runner = RegisterRunner();
        var (runId, revisionId) = WriteRun(_root, Services, AgentMode.Tune);
        var reply = StatusReply(runId, revisionId).Replace("Tune", "Invalid", StringComparison.Ordinal);
        runner.Enqueue(CliResult(AgentCliCompletion.Exited, 0, reply));

        var result = await RunService.GetStatusAsync(runId);

        Assert.Equal(AgentWorkbenchOutcome.ExecutionFailure, result.Outcome);
        Assert.Equal("Studio could not read the run status.", result.Message);
        Assert.Equal(revisionId, result.Status?.CurrentRevisionId);
        Assert.Equal(result.Message, Journal.Find(result.OperationId)?.Sentence);
    }

    /// <summary>Returns the CLI timeout and records the first successful read time as stale.</summary>
    [Fact]
    public async Task GetStatusAsync_FailsAfterEarlierSuccess_MarksRunStaleWithFirstReadTime()
    {
        var runner = RegisterRunner();
        var (runId, revisionId) = WriteRun(_root, Services, AgentMode.Tune);
        var success = CliResult(AgentCliCompletion.Exited, 0, StatusReply(runId, revisionId));
        runner.Enqueue(success);
        runner.Enqueue(CliResult(AgentCliCompletion.TimedOut));
        runner.Enqueue(success);

        Assert.Equal(AgentWorkbenchOutcome.Succeeded, (await RunService.GetStatusAsync(runId)).Outcome);
        var result = await RunService.GetStatusAsync(runId);

        Assert.Equal(AgentWorkbenchOutcome.ExecutionFailure, result.Outcome);
        Assert.Equal("The agent request timed out.", result.Message);
        Assert.Equal(result.Message, Journal.Find(result.OperationId)?.Sentence);
        Assert.Equal(RunStartedAt, ReadStatus.GetStaleSince(runId, AgentRunService.StatusKind));

        Assert.Equal(AgentWorkbenchOutcome.Succeeded, (await RunService.GetStatusAsync(runId)).Outcome);
        Assert.Null(ReadStatus.GetStaleSince(runId, AgentRunService.StatusKind));
    }

    /// <summary>Leaves scoped read state intact when the caller cancels or the CLI reports an active command.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData(nameof(AgentCliCompletion.StillRunning))]
    [InlineData(nameof(AgentCliCompletion.AlreadyRunning))]
    public async Task GetStatusAsync_CancelledOrCommandRunning_PreservesCacheAndStaleness(string? completion)
    {
        var runner = RegisterRunner();
        var (runId, revisionId) = WriteRun(_root, Services, AgentMode.Tune);
        runner.Enqueue(CliResult(AgentCliCompletion.Exited, 0, StatusReply(runId, revisionId)));
        var initial = await RunService.GetStatusAsync(runId);
        var cache = Services.GetRequiredService<AgentRunReadCache>();
        ReadStatus.MarkStale(runId, "status", RunStartedAt);

        if (completion is { } state)
        {
            runner.Enqueue(CliResult(Enum.Parse<AgentCliCompletion>(state)));
            Assert.Equal(AgentWorkbenchOutcome.ExecutionFailure, (await RunService.GetStatusAsync(runId)).Outcome);
        }
        else
        {
            using var cancellation = new CancellationTokenSource();
            var pending = new TaskCompletionSource<AgentCliRunResult>();
            runner.Enqueue(pending.Task);
            var read = RunService.GetStatusAsync(runId, cancellation.Token);
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read);
        }

        Assert.True(cache.TryGet<AgentRunStatus>(runId, "status", out var cached, out var readAt));
        Assert.Same(initial.Value, cached);
        Assert.Equal(RunStartedAt, readAt);
        Assert.Equal(RunStartedAt, ReadStatus.GetStaleSince(runId, AgentRunService.StatusKind));
    }

    /// <summary>Reports missing, corrupt, and unsupported stored settings without defaulting either setting.</summary>
    [Theory]
    [InlineData(AgentRunReadStatus.NotFound)]
    [InlineData(AgentRunReadStatus.Unreadable)]
    [InlineData(AgentRunReadStatus.UnsupportedFormat)]
    public async Task GetStatusAsync_CliSucceedsAndStoredRunUnreadableWithNoCache_ReturnsExecutionFailureWithJournaledDiagnostic(
        AgentRunReadStatus readStatus)
    {
        var loggerProvider = new CapturingLoggerProvider();
        var runner = RegisterRunner(loggerProvider);
        var (runId, revisionId) = WriteRun(_root, Services, AgentMode.Tune);
        var path = StatePath(_root, runId);
        switch (readStatus)
        {
            case AgentRunReadStatus.NotFound:
                Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);
                break;
            case AgentRunReadStatus.Unreadable:
                File.WriteAllText(path, "garbage");
                break;
            case AgentRunReadStatus.UnsupportedFormat:
                WriteUnsupportedState(path);
                break;
        }
        var stored = Services.GetRequiredService<AgentRunStoreReader>().ReadRun(runId);
        Assert.Equal(readStatus, stored.Status);
        runner.Enqueue(CliResult(AgentCliCompletion.Exited, 0, StatusReply(runId, revisionId)));

        var result = await RunService.GetStatusAsync(runId);

        Assert.Equal(AgentWorkbenchOutcome.ExecutionFailure, result.Outcome);
        Assert.Null(result.Value);
        Assert.Equal("Studio read the run status but could not read the run's stored settings, so nothing was guessed.", result.Message);
        Assert.Equal(1, result.SchemaVersion);
        Assert.Equal(revisionId, result.Status?.CurrentRevisionId);
        var failure = Assert.IsType<AgentCliFailure>(Journal.Find(result.OperationId));
        Assert.Equal(result.Message, failure.Sentence);
        Assert.Equal("none", failure.CliErrorCode);
        Assert.Equal(new AgentCliFailureDetail[]
        {
            new("Command", "status"), new("Stored run read", readStatus.ToString()), new("Reason", stored.Detail ?? string.Empty)
        }, failure.Details);
        var warning = Assert.Single(loggerProvider.Logger.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Contains(readStatus.ToString(), warning.Message);
    }

    /// <summary>Uses cached stored settings while retaining the original read time.</summary>
    [Fact]
    public async Task GetStatusAsync_CliSucceedsAndStoredRunUnreadableWithCache_ReturnsStatusMarkedStale()
    {
        var runner = RegisterRunner();
        var (runId, revisionId) = WriteRun(_root, Services, AgentMode.Tune, AgentPoolMode.AllLegal);
        var reply = CliResult(AgentCliCompletion.Exited, 0, StatusReply(runId, revisionId));
        runner.Enqueue(reply);
        runner.Enqueue(reply);
        Assert.Equal(AgentWorkbenchOutcome.Succeeded, (await RunService.GetStatusAsync(runId)).Outcome);
        File.WriteAllText(StatePath(_root, runId), "garbage");

        var result = await RunService.GetStatusAsync(runId);

        Assert.Equal(AgentWorkbenchOutcome.Succeeded, result.Outcome);
        var status = Assert.IsType<AgentRunStatus>(result.Value);
        Assert.Equal(AgentPoolMode.AllLegal, status.Pool);
        Assert.Equal(AgentProvider.ProductionCategories, status.KnowledgeSource);
        Assert.Equal(RunStartedAt, ReadStatus.GetStaleSince(runId, AgentRunService.SettingsKind));
    }

    /// <summary>Uses separate read times for fresh status and cached settings.</summary>
    [Fact]
    public async Task GetStatusAsync_SettingsFallbackThenStatusFailure_UsesLatestStatusReadTime()
    {
        var clock = new ManualAgentTimeProvider();
        Services.AddSingleton<TimeProvider>(clock);
        var runner = RegisterRunner();
        var (runId, revisionId) = WriteRun(_root, Services, AgentMode.Tune);
        var reply = CliResult(AgentCliCompletion.Exited, 0, StatusReply(runId, revisionId));
        runner.Enqueue(reply);
        runner.Enqueue(reply);
        runner.Enqueue(CliResult(AgentCliCompletion.TimedOut));

        var firstRead = clock.GetUtcNow();
        Assert.Equal(AgentWorkbenchOutcome.Succeeded, (await RunService.GetStatusAsync(runId)).Outcome);
        File.WriteAllText(StatePath(_root, runId), "garbage");
        clock.Advance(TimeSpan.FromMinutes(1));
        var secondRead = clock.GetUtcNow();
        Assert.Equal(AgentWorkbenchOutcome.Succeeded, (await RunService.GetStatusAsync(runId)).Outcome);
        clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(AgentWorkbenchOutcome.ExecutionFailure, (await RunService.GetStatusAsync(runId)).Outcome);

        Assert.Equal(firstRead, ReadStatus.GetStaleSince(runId, AgentRunService.SettingsKind));
        Assert.Equal(secondRead, ReadStatus.GetStaleSince(runId, AgentRunService.StatusKind));
    }

    /// <summary>Clears the cached settings mark once the stored settings can be read again.</summary>
    [Fact]
    public async Task GetStatusAsync_StoredSettingsBecomeReadable_ClearsSettingsStaleMark()
    {
        var runner = RegisterRunner();
        var (runId, revisionId) = WriteRun(_root, Services, AgentMode.Tune, AgentPoolMode.AllLegal);
        var reply = CliResult(AgentCliCompletion.Exited, 0, StatusReply(runId, revisionId));
        runner.Enqueue(reply);
        runner.Enqueue(reply);
        runner.Enqueue(reply);
        var statePath = StatePath(_root, runId);
        var state = File.ReadAllBytes(statePath);
        Assert.Equal(AgentWorkbenchOutcome.Succeeded, (await RunService.GetStatusAsync(runId)).Outcome);
        File.WriteAllText(statePath, "garbage");
        Assert.Equal(AgentWorkbenchOutcome.Succeeded, (await RunService.GetStatusAsync(runId)).Outcome);
        Assert.Equal(RunStartedAt, ReadStatus.GetStaleSince(runId, AgentRunService.SettingsKind));

        File.WriteAllBytes(statePath, state);
        Assert.Equal(AgentWorkbenchOutcome.Succeeded, (await RunService.GetStatusAsync(runId)).Outcome);

        Assert.Null(ReadStatus.GetStaleSince(runId, AgentRunService.SettingsKind));
    }

    /// <summary>Keeps cached runs in the listing with the time of the original read, even after filtering.</summary>
    [Fact]
    public async Task ListRunsAsync_PreviouslyListedRunBecomesUnreadable_ReturnsStaleSummary()
    {
        Services.AddStoreBackedAgentWorkbench(_root);
        var runId = CreateRun(AgentMode.Tune);
        var started = DateTimeOffset.UtcNow;
        var first = await RunService.ListRunsAsync(new() { Mode = AgentMode.Trim });
        var finished = DateTimeOffset.UtcNow;
        Assert.Empty(first.Value!);
        File.WriteAllText(StatePath(_root, runId), "garbage");

        var second = await RunService.ListRunsAsync(new() { Mode = AgentMode.Tune });
        var filtered = await RunService.ListRunsAsync(new() { Mode = AgentMode.Trim });

        Assert.Equal(runId, Assert.Single(second.Value!).RunId);
        Assert.Empty(filtered.Value!);
        Assert.InRange(ReadStatus.GetStaleSince(runId, AgentRunService.SummaryKind)!.Value, started, finished);
        Assert.Equal(0, ReadStatus.SkippedRunFolders);
    }

    /// <summary>Retains a summary mark after a status read and clears it after a readable listing.</summary>
    [Fact]
    public async Task ListRunsAsync_SummaryIsStaleAfterSuccessfulStatus_ClearsSummaryMark()
    {
        var runner = RegisterRunner();
        var (runId, revisionId) = WriteRun(_root, Services, AgentMode.Tune);
        Assert.Equal(runId, Assert.Single((await RunService.ListRunsAsync(new())).Value!).RunId);
        var cache = Services.GetRequiredService<AgentRunReadCache>();
        Assert.True(cache.TryGet<DeckFlow.Core.Agent.Workbench.AgentRunSummary>(runId, "summary", out _, out var firstReadAt));
        var path = StatePath(_root, runId);
        var state = File.ReadAllBytes(path);
        File.WriteAllText(path, "garbage");
        Assert.Equal(runId, Assert.Single((await RunService.ListRunsAsync(new())).Value!).RunId);
        Assert.Equal(firstReadAt, ReadStatus.GetStaleSince(runId, AgentRunService.SummaryKind));
        File.WriteAllBytes(path, state);

        runner.Enqueue(CliResult(AgentCliCompletion.Exited, 0, StatusReply(runId, revisionId)));
        Assert.Equal(AgentWorkbenchOutcome.Succeeded, (await RunService.GetStatusAsync(runId)).Outcome);
        Assert.Equal(firstReadAt, ReadStatus.GetStaleSince(runId, AgentRunService.SummaryKind));

        Assert.Equal(runId, Assert.Single((await RunService.ListRunsAsync(new())).Value!).RunId);
        Assert.Null(ReadStatus.GetStaleSince(runId, AgentRunService.SummaryKind));
    }

    /// <summary>Counts unreadable folders before filtering and preserves the count if listing fails.</summary>
    [Fact]
    public async Task ListRunsAsync_UnseenUnreadableRun_CountsSkippedFolderBeforeFiltering()
    {
        Services.AddStoreBackedAgentWorkbench(_root);
        var runId = CreateRun(AgentMode.Tune);
        File.WriteAllText(StatePath(_root, runId), "garbage");

        var result = await RunService.ListRunsAsync(new() { Mode = AgentMode.Trim });

        Assert.Empty(result.Value!);
        Assert.Equal(1, ReadStatus.SkippedRunFolders);
        Assert.Null(ReadStatus.GetStaleSince(runId, AgentRunService.SummaryKind));

        var runs = Path.Combine(_root, "agent-runs");
        Directory.Move(runs, Path.Combine(_root, "moved-runs"));
        File.WriteAllText(runs, string.Empty);
        var failed = await RunService.ListRunsAsync(new());
        Assert.Equal(AgentWorkbenchOutcome.ExecutionFailure, failed.Outcome);
        Assert.Equal(1, ReadStatus.SkippedRunFolders);
    }

    /// <summary>Returns committed history and detail and falls back to each cached value after corruption.</summary>
    [Fact]
    public async Task GetRevisionAsync_UnreadableAfterSuccessfulReads_ReturnsCachedDetailAndHistory()
    {
        Services.AddStoreBackedAgentWorkbench(_root);
        var (runId, revisionId) = WriteRun(_root, Services, AgentMode.Tune);
        var history = await RunService.GetRevisionHistoryAsync(runId);
        var detail = await RunService.GetRevisionAsync(runId, revisionId);
        Assert.Equal(AgentWorkbenchOutcome.Succeeded, history.Outcome);
        Assert.Equal(AgentWorkbenchOutcome.Succeeded, detail.Outcome);
        Assert.Equal(revisionId, Assert.Single(history.Value!).RevisionId);
        Assert.Equal(revisionId, detail.Value!.Lineage.RevisionId);
        File.WriteAllText(StatePath(_root, runId), "garbage");

        var staleHistory = await RunService.GetRevisionHistoryAsync(runId);
        var staleDetail = await RunService.GetRevisionAsync(runId, revisionId);

        Assert.Equal(AgentWorkbenchOutcome.Succeeded, staleHistory.Outcome);
        Assert.Equal(AgentWorkbenchOutcome.Succeeded, staleDetail.Outcome);
        Assert.Same(history.Value, staleHistory.Value);
        Assert.Same(detail.Value, staleDetail.Value);
        Assert.Equal(RunStartedAt, ReadStatus.GetStaleSince(runId, AgentRunService.HistoryKind));
        Assert.Equal(RunStartedAt, ReadStatus.GetStaleSince(runId, AgentRunService.RevisionKind(revisionId)));
        Assert.Equal(AgentWorkbenchOutcome.ExecutionFailure, (await RunService.GetRevisionAsync(runId, Guid.NewGuid())).Outcome);
    }

    /// <summary>Retains a history mark after a listing and clears it after a readable history read.</summary>
    [Fact]
    public async Task GetRevisionHistoryAsync_HistoryIsStaleAfterSuccessfulListing_ClearsHistoryMark()
    {
        Services.AddStoreBackedAgentWorkbench(_root);
        var (runId, revisionId) = WriteRun(_root, Services, AgentMode.Tune);
        var first = await RunService.GetRevisionHistoryAsync(runId);
        Assert.Equal(revisionId, Assert.Single(first.Value!).RevisionId);
        var path = StatePath(_root, runId);
        var state = File.ReadAllBytes(path);
        File.WriteAllText(path, "garbage");
        Assert.Same(first.Value, (await RunService.GetRevisionHistoryAsync(runId)).Value);
        Assert.Equal(RunStartedAt, ReadStatus.GetStaleSince(runId, AgentRunService.HistoryKind));
        File.WriteAllBytes(path, state);

        Assert.Equal(runId, Assert.Single((await RunService.ListRunsAsync(new())).Value!).RunId);
        Assert.Equal(RunStartedAt, ReadStatus.GetStaleSince(runId, AgentRunService.HistoryKind));

        Assert.Equal(revisionId, Assert.Single((await RunService.GetRevisionHistoryAsync(runId)).Value!).RevisionId);
        Assert.Null(ReadStatus.GetStaleSince(runId, AgentRunService.HistoryKind));
    }

    /// <summary>Clears the recovered revision's mark and retains the mark for a different revision.</summary>
    [Fact]
    public async Task GetRevisionAsync_RevisionRecovers_ClearsOnlyItsOwnMark()
    {
        Services.AddStoreBackedAgentWorkbench(_root);
        var (runId, revisionId) = WriteRun(_root, Services, AgentMode.Tune);
        var first = await RunService.GetRevisionAsync(runId, revisionId);
        Assert.Equal(revisionId, first.Value!.Lineage.RevisionId);
        var path = StatePath(_root, runId);
        var state = File.ReadAllBytes(path);
        File.WriteAllText(path, "garbage");
        Assert.Same(first.Value, (await RunService.GetRevisionAsync(runId, revisionId)).Value);
        var later = RunStartedAt.AddMinutes(1);
        var otherRevision = AgentRunService.RevisionKind(Guid.NewGuid());
        ReadStatus.MarkStale(runId, otherRevision, later);
        Assert.Equal(RunStartedAt, ReadStatus.GetStaleSince(runId, AgentRunService.RevisionKind(revisionId)));
        File.WriteAllBytes(path, state);

        var recovered = await RunService.GetRevisionAsync(runId, revisionId);
        Assert.Equal(revisionId, recovered.Value!.Lineage.RevisionId);
        Assert.Null(ReadStatus.GetStaleSince(runId, AgentRunService.RevisionKind(revisionId)));
        Assert.Equal(later, ReadStatus.GetStaleSince(runId, otherRevision));
    }

    /// <summary>Reports each stale read independently and clears only the requested mark.</summary>
    [Fact]
    public void StaleRuns_TwoReadKindsWithDifferentTimes_ReturnsEarliestRemainingTime()
    {
        var runId = Guid.NewGuid();
        var status = new AgentWorkbenchReadStatus();
        var later = RunStartedAt.AddMinutes(1);
        status.MarkStale(runId, "status", RunStartedAt);
        status.MarkStale(runId, "history", later);

        Assert.Equal(RunStartedAt, status.GetStaleSince(runId, "status"));

        status.ClearStale(runId, "status");
        Assert.Null(status.GetStaleSince(runId, "status"));
        Assert.Equal(later, status.GetStaleSince(runId, "history"));
    }

    /// <summary>Rejects missing history and missing revisions with their distinct codes.</summary>
    [Fact]
    public async Task GetRevisionHistoryAsync_MissingRun_ReturnsStateMissingAndMissingRevisionIsRejected()
    {
        Services.AddStoreBackedAgentWorkbench(_root);
        var runId = CreateRun(AgentMode.Tune);

        var history = await RunService.GetRevisionHistoryAsync(Guid.NewGuid());
        var detail = await RunService.GetRevisionAsync(runId, Guid.NewGuid());

        Assert.Equal(AgentWorkbenchOutcome.Rejected, history.Outcome);
        Assert.Equal(AgentErrorCode.StateMissing, history.ErrorCode);
        Assert.Equal(AgentWorkbenchOutcome.Rejected, detail.Outcome);
        Assert.Equal(AgentErrorCode.RevisionNotFound, detail.ErrorCode);
    }

    /// <summary>Reports version incompatibility for both revision reader methods.</summary>
    [Fact]
    public async Task GetRevisionAsync_UnsupportedStoredFormat_ReturnsExecutionFailureForHistoryAndDetail()
    {
        Services.AddStoreBackedAgentWorkbench(_root);
        var (runId, revisionId) = WriteRun(_root, Services, AgentMode.Tune);
        WriteUnsupportedState(StatePath(_root, runId));

        var history = await RunService.GetRevisionHistoryAsync(runId);
        var detail = await RunService.GetRevisionAsync(runId, revisionId);

        Assert.Equal(AgentWorkbenchOutcome.ExecutionFailure, history.Outcome);
        Assert.Equal(AgentWorkbenchOutcome.ExecutionFailure, detail.Outcome);
        Assert.Contains("different DeckFlow build wrote this run", history.Message);
        Assert.Contains("different DeckFlow build wrote this run", detail.Message);
    }

    /// <summary>Reads must ignore cached history and detail after deletion or a format change.</summary>
    [Theory]
    [InlineData(false, AgentWorkbenchOutcome.Rejected)]
    [InlineData(true, AgentWorkbenchOutcome.ExecutionFailure)]
    public async Task GetRevisionAsync_NonTransientFailureWithCache_ReturnsFailure(bool unsupported, AgentWorkbenchOutcome outcome)
    {
        Services.AddStoreBackedAgentWorkbench(_root);
        var logs = new CapturingLoggerProvider();
        Services.AddLogging(logging => logging.AddProvider(logs));
        var (runId, revisionId) = WriteRun(_root, Services, AgentMode.Tune);
        Assert.NotNull((await RunService.GetRevisionHistoryAsync(runId)).Value);
        Assert.NotNull((await RunService.GetRevisionAsync(runId, revisionId)).Value);
        var path = StatePath(_root, runId);
        if (unsupported)
        {
            WriteUnsupportedState(path);
        }
        else
        {
            Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);
        }

        var history = await RunService.GetRevisionHistoryAsync(runId);
        var detail = await RunService.GetRevisionAsync(runId, revisionId);

        Assert.Equal(outcome, history.Outcome);
        Assert.Null(history.Value);
        Assert.Equal(outcome, detail.Outcome);
        Assert.Null(detail.Value);
        var readStatus = unsupported ? AgentRunReadStatus.UnsupportedFormat : AgentRunReadStatus.NotFound;
        Assert.Collection(logs.Logger.Entries.Where(entry => entry.Level == LogLevel.Warning),
            entry => Assert.Equal($"Run {runId} history read failed with read status {readStatus} (correlation {history.OperationId}).", entry.Message),
            entry => Assert.Equal($"Run {runId} revision:{revisionId:D} read failed with read status {readStatus} (correlation {detail.OperationId}).", entry.Message));
    }

    private FakeAgentCliRunner RegisterRunner(CapturingLoggerProvider? loggerProvider = null)
    {
        Services.AddStoreBackedAgentWorkbench(_root);
        if (loggerProvider is not null)
        {
            Services.AddLogging(logging => logging.AddProvider(loggerProvider));
        }

        var runner = new FakeAgentCliRunner();
        Services.AddSingleton<IAgentCliRunner>(runner);
        return runner;
    }

    private AgentCliFailureJournal Journal => Services.GetRequiredService<AgentCliFailureJournal>();

    private AgentWorkbenchReadStatus ReadStatus => Services.GetRequiredService<AgentWorkbenchReadStatus>();

    private static void WriteUnsupportedState(string path)
    {
        const string payload = """{"schemaVersion":3}""";
        var hash = AgentHash.Sha256(Encoding.UTF8.GetBytes(payload));
        File.WriteAllText(path, $$"""{"sha256":"{{hash}}","payload":{{payload}}}""");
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

    private async Task<AgentRunInitializationResult> InitializeWithoutTempFolderAsync(
        AgentInitializeRunRequest request, AgentWorkbenchOperationContext context)
    {
        var folderCreations = 0;
        AgentCliTempFolder CreateTempFolder()
        {
            folderCreations++;
            return new AgentCliTempFolder(
                Services.GetRequiredService<TimeProvider>(), Services.GetRequiredService<ILogger<AgentRunService>>());
        }

        var service = ActivatorUtilities.CreateInstance<AgentRunService>(Services, (Func<AgentCliTempFolder>)CreateTempFolder);
        var result = await service.InitializeAsync(request, context);

        Assert.Equal(0, folderCreations);
        return result;
    }

    private Guid CreateRun(AgentMode mode) => WriteRun(_root, Services, mode).RunId;

    internal static (Guid RunId, Guid RevisionId) WriteRun(
        string root, IServiceProvider services, AgentMode mode, AgentPoolMode poolMode = AgentPoolMode.OriginalOnly)
    {
        var store = new AgentRunStore(root, services.GetRequiredService<IAgentRunRootProbe>(), RunClock, retryCount: 0);
        var pool = new AgentPoolSeal { Mode = poolMode, ExplicitUserApproval = poolMode != AgentPoolMode.OriginalOnly };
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
            Pool = pool,
            Authorization = new AgentRunAuthorization
            {
                AuthorizedBy = AgentAuthority.User,
                RunFamilyId = runId,
                Mode = mode,
                InputHash = initial.DeckHash,
                Pool = pool,
                KnowledgeSource = AgentProvider.ProductionCategories,
                Budget = new AgentBudgetSeal
                {
                    Limits = new AgentBudget { Observations = 1, Proposals = 1, AcceptedRevisions = 1, Duration = TimeSpan.FromMinutes(5) },
                    StartedAt = RunStartedAt,
                    Deadline = RunStartedAt.AddMinutes(5),
                },
            },
        };
        Assert.Null(store.Create(spec, initial).Error);
        return (runId, initial.RevisionId);
    }

    internal static string StatePath(string root, Guid runId) =>
        Path.Combine(root, "agent-runs", runId.ToString("D"), "state.json");

    internal static AgentCliRunResult CliResult(AgentCliCompletion completion, int? exitCode = null, string stdout = "") =>
        new(Guid.Empty, completion, exitCode, Encoding.UTF8.GetBytes(stdout), false, string.Empty, TimeSpan.Zero,
            @"C:\DeckFlow\deckflow.exe", null, null);

    internal static string StatusReply(Guid runId, Guid revisionId, bool ok = true, int schemaVersion = 1, string error = "null") =>
        $$"""
        {
          "schemaVersion": {{schemaVersion}},
          "command": "status",
          "ok": {{(ok ? "true" : "false")}},
          "runId": "{{runId}}",
          "data": {
            "mode": "Tune",
            "goals": [],
            "decklistRevisionId": "{{revisionId}}",
            "decklist": [{"cardId": "30000000-0000-0000-0000-000000000001", "name": "Island", "quantity": 3, "zone": "MainDeck"}],
            "goldfish": {"isValid": false, "rejection": null}
          },
          "status": {
            "state": "Finalized",
            "currentRevisionId": "{{revisionId}}",
            "selectedRevisionId": null,
            "budget": {
              "limits": {"observations": 1, "proposals": 1, "acceptedRevisions": 1, "duration": "00:05:00"},
              "used": {"observations": 0, "proposals": 0, "acceptedRevisions": 0, "duration": "00:00:00"},
              "remaining": {"observations": 1, "proposals": 1, "acceptedRevisions": 1, "duration": "00:05:00"},
              "exhaustedCounters": []
            },
            "deadline": "2026-12-11T16:05:00+00:00",
            "enabledFlags": [],
            "evidence": {"cachedObservations": 0, "observationHealth": []},
            "unmetRequirements": [],
            "unverifiedGates": null
          },
          "error": {{error}}
        }
        """;

    private static AgentDraftRunSpecRequest DraftRequest() => new()
    {
        SourceKind = AgentDraftDeckSourceKind.DecklistText,
        Source = "1 Sol Ring",
    };

    internal static AgentInitializeRunRequest InitializeRequest(Guid? runId = null)
    {
        var commanderId = Guid.NewGuid();
        return new()
        {
            Spec = new()
            {
                SchemaVersion = 1,
                Mode = AgentMode.Tune,
                RunId = runId,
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

    internal static AgentWorkbenchOperationContext CreateContext() => new()
    {
        OperationId = Guid.NewGuid(),
        Caller = AgentWorkbenchCaller.Owner,
    };
}
