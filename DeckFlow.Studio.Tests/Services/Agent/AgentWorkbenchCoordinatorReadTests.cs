using Bunit;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.Services.Agent;
using Microsoft.Extensions.DependencyInjection;
using static DeckFlow.Studio.Tests.Services.Agent.AgentRunServiceTests;

namespace DeckFlow.Studio.Tests.Services.Agent;

/// <summary>Exercises read status and command completion through the Workbench coordinator.</summary>
public sealed class AgentWorkbenchCoordinatorReadTests : BunitContext, IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("deckflow-studio-coordinator-").FullName;
    private readonly FakeAgentCliRunner _runner = new();

    /// <summary>Registers real scoped Workbench services with a scripted CLI.</summary>
    public AgentWorkbenchCoordinatorReadTests()
    {
        Services.AddSingleton(RunClock);
        Services.AddStoreBackedAgentWorkbench(_root);
        Services.AddSingleton<IAgentCliRunner>(_runner);
    }

    /// <summary>Retains the existing snapshot and first read time when a later status call fails.</summary>
    [Fact]
    public async Task LoadAsync_StatusFailsAfterSuccessfulOpen_KeepsLastSnapshotMarkedStale()
    {
        var (runId, revisionId) = WriteRun(_root, Services, AgentMode.Tune);
        var key = runId.ToString();
        _runner.Enqueue(CliResult(AgentCliCompletion.Exited, 0, StatusReply(runId, revisionId)));
        var snapshot = await Coordinator.LoadAsync(key);
        Assert.NotNull(snapshot);
        Assert.Null(Coordinator.GetStaleSince(key));

        _runner.Enqueue(CliResult(AgentCliCompletion.TimedOut));
        var stale = await Coordinator.LoadAsync(key);

        Assert.Same(snapshot, stale);
        Assert.Same(snapshot, Coordinator.GetSnapshot(key));
        Assert.Equal(RunStartedAt, Coordinator.GetStaleSince(key));
        var failure = Assert.IsType<AgentCliFailure>(Coordinator.LastLoadFailure);
        Assert.Same(failure, Coordinator.GetLoadFailure(key));
        Assert.Same(failure, Services.GetRequiredService<AgentCliFailureJournal>().Find(failure.CorrelationId));
    }

    /// <summary>Keeps the failed status read visible after a readable listing and clears it on recovery.</summary>
    [Fact]
    public async Task LoadAsync_StatusFailsThenListRuns_KeepsSnapshotMarkedStale()
    {
        var (runId, revisionId) = WriteRun(_root, Services, AgentMode.Tune);
        var key = runId.ToString();
        _runner.Enqueue(CliResult(AgentCliCompletion.Exited, 0, StatusReply(runId, revisionId)));
        var snapshot = await Coordinator.LoadAsync(key);
        Assert.NotNull(snapshot);

        _runner.Enqueue(CliResult(AgentCliCompletion.TimedOut));
        Assert.Same(snapshot, await Coordinator.LoadAsync(key));
        var listed = Assert.Single(await Coordinator.ListRunsAsync());

        Assert.Equal(key, listed.RunId);
        Assert.Equal(RunStartedAt, Coordinator.GetStaleSince(key));
        Assert.Null(listed.StaleSince);
        Assert.Same(snapshot, Coordinator.GetSnapshot(key));

        _runner.Enqueue(CliResult(AgentCliCompletion.Exited, 0, StatusReply(runId, revisionId)));
        Assert.NotNull(await Coordinator.LoadAsync(key));
        Assert.Null(Coordinator.GetStaleSince(key));
    }

    /// <summary>Ignores the library mark and marks from revisions that are no longer current.</summary>
    [Fact]
    public async Task GetStaleSince_CurrentRevisionChanges_IgnoresSummaryAndPreviousRevision()
    {
        var (runId, revisionId) = WriteRun(_root, Services, AgentMode.Tune);
        var key = runId.ToString();
        var readStatus = Services.GetRequiredService<AgentWorkbenchReadStatus>();
        readStatus.MarkStale(runId, "summary", RunStartedAt);
        _runner.Enqueue(CliResult(AgentCliCompletion.Exited, 0, StatusReply(runId, revisionId)));
        Assert.NotNull(await Coordinator.LoadAsync(key));
        Assert.Null(Coordinator.GetStaleSince(key));

        readStatus.MarkStale(runId, $"revision:{revisionId:D}", RunStartedAt);
        Assert.Equal(RunStartedAt, Coordinator.GetStaleSince(key));

        var nextRevision = Guid.NewGuid();
        _runner.Enqueue(CliResult(AgentCliCompletion.Exited, 0, StatusReply(runId, nextRevision)));
        Assert.Equal(nextRevision.ToString(), (await Coordinator.LoadAsync(key))!.CurrentRevisionId);
        Assert.Null(Coordinator.GetStaleSince(key));
    }

    /// <summary>Keeps the failed load diagnostic while the library is displayed.</summary>
    [Fact]
    public async Task ListRunsAsync_AfterFailedLoad_KeepsLastLoadFailure()
    {
        var (runId, revisionId) = WriteRun(_root, Services, AgentMode.Tune);
        var key = runId.ToString();
        _runner.Enqueue(CliResult(AgentCliCompletion.TimedOut));

        Assert.Null(await Coordinator.LoadAsync(key));
        Assert.Null(Coordinator.GetSnapshot(key));
        var failure = Assert.IsType<AgentCliFailure>(Coordinator.LastLoadFailure);

        Assert.Single(await Coordinator.ListRunsAsync());
        Assert.Same(failure, Coordinator.LastLoadFailure);
        Assert.Same(failure, Coordinator.GetLoadFailure(key));

        var pending = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _runner.Enqueue(pending.Task);
        var retry = Coordinator.LoadAsync(key);
        Assert.Null(Coordinator.LastLoadFailure);
        Assert.Null(Coordinator.GetLoadFailure(key));
        pending.SetResult(CliResult(AgentCliCompletion.Exited, 0, StatusReply(runId, revisionId)));
        Assert.NotNull(await retry);
    }

    /// <summary>Retains each run's diagnostic when the earlier load completes last.</summary>
    [Fact]
    public async Task LoadAsync_EarlierRunFailsAfterLaterRun_KeepsLaterLoadFailure()
    {
        var earlier = Guid.NewGuid();
        var later = Guid.NewGuid();
        var pending = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _runner.Enqueue(pending.Task);
        _runner.Enqueue(CliResult(AgentCliCompletion.TimedOut));

        var earlierLoad = Coordinator.LoadAsync(earlier.ToString());
        Assert.Null(await Coordinator.LoadAsync(later.ToString()));
        var laterFailure = Assert.IsType<AgentCliFailure>(Coordinator.LastLoadFailure);
        Assert.Same(laterFailure, Coordinator.GetLoadFailure(later.ToString()));

        pending.SetResult(CliResult(AgentCliCompletion.Exited, 4, StatusReply(earlier, Guid.NewGuid(), ok: false,
            error: """{"code":"StateMissing","message":"Missing run"}""")));
        Assert.Null(await earlierLoad);

        Assert.Same(laterFailure, Coordinator.LastLoadFailure);
        Assert.Same(laterFailure, Coordinator.GetLoadFailure(later.ToString()));
        var earlierFailure = Assert.IsType<AgentCliFailure>(Coordinator.GetLoadFailure(earlier.ToString()));
        Assert.Equal("StateMissing", earlierFailure.CliErrorCode);
        Assert.NotEqual(laterFailure.CorrelationId, earlierFailure.CorrelationId);
    }

    /// <summary>Builds a diagnostic from the result when the service has no journal entry.</summary>
    [Fact]
    public async Task LoadAsync_FailedStatusWithoutJournalEntry_ReturnsFallbackDiagnostic()
    {
        var fake = new FakeAgentServices(AgentMode.Tune) { StatusMissing = true };
        Services.AddSingleton<IAgentRunService>(fake);

        Assert.Null(await Coordinator.LoadAsync(fake.RunId.ToString()));

        var failure = Assert.IsType<AgentCliFailure>(Coordinator.LastLoadFailure);
        Assert.Equal("Status missing", failure.Sentence);
        Assert.Equal("none", failure.CliErrorCode);
        Assert.Equal(Guid.Empty, failure.CorrelationId);
        Assert.Empty(failure.Details);
        Assert.Same(failure, Coordinator.GetLoadFailure(fake.RunId.ToString()));
    }

    /// <summary>Keeps the newer failure when an earlier load for the same run fails late.</summary>
    [Fact]
    public async Task LoadAsync_EarlierLoadForSameRunFailsLate_KeepsNewerFailure()
    {
        var runId = Guid.NewGuid();
        var key = runId.ToString();
        var pending = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _runner.Enqueue(pending.Task);
        _runner.Enqueue(CliResult(AgentCliCompletion.TimedOut));

        var earlier = Coordinator.LoadAsync(key);
        Assert.Null(await Coordinator.LoadAsync(key));
        var newer = Assert.IsType<AgentCliFailure>(Coordinator.GetLoadFailure(key));

        pending.SetResult(CliResult(AgentCliCompletion.Exited, 4, StatusReply(runId, Guid.NewGuid(), ok: false,
            error: """{"code":"StateMissing","message":"Missing run"}""")));
        Assert.Null(await earlier.WaitAsync(TimeSpan.FromSeconds(15)));
        Assert.Same(newer, Coordinator.GetLoadFailure(key));
        Assert.Same(newer, Coordinator.LastLoadFailure);
    }

    /// <summary>Stores the older successful read and preserves the newer CLI failure.</summary>
    [Fact]
    public async Task LoadAsync_OlderSuccessEndsAfterNewerFailure_StoresSuccessfulDeckAndKeepsFailure()
    {
        var (runId, revisionId) = WriteRun(_root, Services, AgentMode.Tune);
        var key = runId.ToString();
        var reply = StatusReply(runId, revisionId);
        var pending = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _runner.Enqueue(CliResult(AgentCliCompletion.Exited, 0, reply));
        _runner.Enqueue(pending.Task.WaitAsync(TimeSpan.FromSeconds(15)));
        _runner.Enqueue(CliResult(AgentCliCompletion.TimedOut));
        var initial = await Coordinator.LoadAsync(key);
        Assert.NotNull(initial);

        var older = Coordinator.LoadAsync(key);
        Assert.Same(initial, await Coordinator.LoadAsync(key));
        var failure = Assert.IsType<AgentCliFailure>(Coordinator.GetLoadFailure(key));
        pending.SetResult(CliResult(AgentCliCompletion.Exited, 0,
            reply.Replace("Island", "Updated Island", StringComparison.Ordinal)));
        var completed = await older.WaitAsync(TimeSpan.FromSeconds(15));

        Assert.NotNull(completed);
        Assert.Same(completed, Coordinator.GetSnapshot(key));
        Assert.Equal("Updated Island", Assert.Single(completed.Deck).Name);
        Assert.Same(failure, Coordinator.GetLoadFailure(key));
        Assert.Same(failure, Coordinator.LastLoadFailure);
    }

    /// <summary>Returns either mark on its own and the earlier mark when both exist.</summary>
    [Theory]
    [InlineData(1, null, 1)]
    [InlineData(null, 1, 1)]
    [InlineData(2, 1, 1)]
    public async Task GetStaleSince_SettingsOrHistoryIsStale_ReturnsEarliestMark(
        int? settingsMinutes, int? historyMinutes, int expectedMinutes)
    {
        var (runId, revisionId) = WriteRun(_root, Services, AgentMode.Tune);
        var key = runId.ToString();
        _runner.Enqueue(CliResult(AgentCliCompletion.Exited, 0, StatusReply(runId, revisionId)));
        Assert.NotNull(await Coordinator.LoadAsync(key));
        var readStatus = Services.GetRequiredService<AgentWorkbenchReadStatus>();
        if (settingsMinutes is int settings)
        {
            readStatus.MarkStale(runId, AgentRunService.SettingsKind, RunStartedAt.AddMinutes(settings));
        }

        if (historyMinutes is int history)
        {
            readStatus.MarkStale(runId, AgentRunService.HistoryKind, RunStartedAt.AddMinutes(history));
        }

        Assert.Equal(RunStartedAt.AddMinutes(expectedMinutes), Coordinator.GetStaleSince(key));
    }

    /// <summary>Surfaces stale summary times and skipped folder counts on the library path.</summary>
    [Fact]
    public async Task ListRunsAsync_StaleAndUnseenUnreadableRuns_SurfacesStaleTimeAndSkippedCount()
    {
        var (cached, _) = WriteRun(_root, Services, AgentMode.Tune);
        Assert.Null(Assert.Single(await Coordinator.ListRunsAsync()).StaleSince);
        var (unseen, _) = WriteRun(_root, Services, AgentMode.Tune);
        File.WriteAllText(StatePath(_root, cached), "garbage");
        File.WriteAllText(StatePath(_root, unseen), "garbage");

        var summary = Assert.Single(await Coordinator.ListRunsAsync());

        Assert.Equal(cached.ToString(), summary.RunId);
        Assert.NotNull(summary.StaleSince);
        Assert.Null(Coordinator.GetStaleSince(summary.RunId));
        Assert.Equal(1, Coordinator.SkippedRunFolders);
    }

    /// <summary>Reports running commands and invokes the subscription only while it is active.</summary>
    [Fact]
    public void SubscribeRunningCommandEnded_CommandReleased_InvokesCallbackOnce()
    {
        var registry = Services.GetRequiredService<AgentCliInFlightRegistry>();
        var runId = Guid.NewGuid();
        var call = new AgentCliInFlightCall(Guid.NewGuid(), runId, "apply", RunStartedAt);
        var ended = 0;

        using (Coordinator.SubscribeRunningCommandEnded(runId.ToString(), () => ended++))
        {
            using (var reservation = registry.TryBegin(call, out _))
            {
                Assert.NotNull(reservation);
                Assert.Equal(call, Assert.Single(Coordinator.GetRunningCommands(runId.ToString())));
                Assert.Equal(0, ended);
            }

            Assert.Equal(1, ended);
            Assert.Empty(Coordinator.GetRunningCommands(runId.ToString()));
        }

        using var invalid = Coordinator.SubscribeRunningCommandEnded("sample-run", () => ended++);
        using (var reservation = registry.TryBegin(call with { OperationId = Guid.NewGuid() }, out _))
        {
            Assert.NotNull(reservation);
            Assert.Empty(Coordinator.GetRunningCommands("sample-run"));
        }

        Assert.Equal(1, ended);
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

    private AgentWorkbenchCoordinator Coordinator => Services.GetRequiredService<AgentWorkbenchCoordinator>();
}
