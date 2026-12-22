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
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(15);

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

    /// <summary>Starts the second status read only after the first has finished.</summary>
    [Fact]
    public async Task LoadAsync_SameRunReadInProgress_StartsSecondReadAfterFirstEnds()
    {
        var (runId, revisionId) = WriteRun(_root, Services, AgentMode.Tune);
        var reply = CliResult(AgentCliCompletion.Exited, 0, StatusReply(runId, revisionId));
        var pending = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _runner.Enqueue(pending.Task);
        _runner.Enqueue(reply);

        var first = Coordinator.LoadAsync(runId.ToString());
        var second = Coordinator.LoadAsync(runId.ToString("B"));
        Assert.Single(_runner.Invocations);
        Assert.False(second.IsCompleted);

        pending.SetResult(reply);
        Assert.All(await Task.WhenAll(first, second).WaitAsync(TestTimeout), snapshot => Assert.NotNull(snapshot));
        Assert.Equal(2, _runner.Invocations.Count);
    }

    /// <summary>Completes a read for a different run while the first status read is held.</summary>
    [Fact]
    public async Task LoadAsync_DifferentRunReadInProgress_DoesNotWait()
    {
        var pending = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (runId, revisionId) = WriteRun(_root, Services, AgentMode.Tune);
        _runner.Enqueue(pending.Task);
        _runner.Enqueue(CliResult(AgentCliCompletion.Exited, 0, StatusReply(runId, revisionId)));

        var first = Coordinator.LoadAsync(Guid.NewGuid().ToString());
        Assert.NotNull(await Coordinator.LoadAsync(runId.ToString()).WaitAsync(TestTimeout));
        Assert.False(first.IsCompleted);
        Assert.Equal(2, _runner.Invocations.Count);

        pending.SetResult(CliResult(AgentCliCompletion.TimedOut));
        Assert.Null(await first.WaitAsync(TestTimeout));
    }

    /// <summary>Cancels a queued load without starting its status read or releasing the gate.</summary>
    [Fact]
    public async Task LoadAsync_CancelledWhileWaiting_ThrowsAndNextReadRuns()
    {
        var key = Guid.NewGuid().ToString();
        var pending = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _runner.Enqueue(pending.Task);
        _runner.Enqueue(CliResult(AgentCliCompletion.TimedOut));
        using var cancellation = new CancellationTokenSource();

        var first = Coordinator.LoadAsync(key);
        var second = Coordinator.LoadAsync(key, cancellation.Token);
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second.WaitAsync(TestTimeout));
        Assert.Single(_runner.Invocations);
        Assert.False(first.IsCompleted);

        pending.SetResult(CliResult(AgentCliCompletion.TimedOut));
        Assert.Null(await first.WaitAsync(TestTimeout));
        Assert.Null(await Coordinator.LoadAsync(key).WaitAsync(TestTimeout));
        Assert.Equal(2, _runner.Invocations.Count);
    }

    /// <summary>Allows the next load to start when the first status read cancels or faults.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LoadAsync_FirstReadCancelledOrThrows_ReleasesNextRead(bool cancel)
    {
        var (runId, revisionId) = WriteRun(_root, Services, AgentMode.Tune);
        var key = runId.ToString();
        var pending = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _runner.Enqueue(pending.Task);
        _runner.Enqueue(CliResult(AgentCliCompletion.Exited, 0, StatusReply(runId, revisionId)));

        var first = Coordinator.LoadAsync(key);
        var second = Coordinator.LoadAsync(key);
        Assert.Single(_runner.Invocations);

        if (cancel)
        {
            pending.SetCanceled();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.WaitAsync(TestTimeout));
        }
        else
        {
            pending.SetException(new InvalidOperationException("Status read failed."));
            await Assert.ThrowsAsync<InvalidOperationException>(() => first.WaitAsync(TestTimeout));
        }

        Assert.NotNull(await second.WaitAsync(TestTimeout));
        Assert.Equal(2, _runner.Invocations.Count);
    }

    /// <summary>Keeps the global failure for the latest request while a preceding request resumes.</summary>
    [Fact]
    public async Task LoadAsync_WaitingReadOfRunA_KeepsLaterRunBFailure()
    {
        var runA = Guid.NewGuid().ToString();
        var runB = Guid.NewGuid().ToString();
        var pending = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _runner.Enqueue(pending.Task);
        _runner.Enqueue(CliResult(AgentCliCompletion.TimedOut));
        _runner.Enqueue(CliResult(AgentCliCompletion.TimedOut));

        var first = Coordinator.LoadAsync(runA);
        var second = Coordinator.LoadAsync(runA);
        Assert.Single(_runner.Invocations);
        Assert.Null(await Coordinator.LoadAsync(runB).WaitAsync(TestTimeout));
        var failure = Assert.IsType<AgentCliFailure>(Coordinator.GetLoadFailure(runB));

        pending.SetResult(CliResult(AgentCliCompletion.TimedOut));
        await Task.WhenAll(first, second).WaitAsync(TestTimeout);
        Assert.Equal(3, _runner.Invocations.Count);
        Assert.NotNull(Coordinator.GetLoadFailure(runA));
        Assert.Same(failure, Coordinator.LastLoadFailure);
    }

    /// <summary>Keeps the timeout from the queued read after the preceding read fails.</summary>
    [Fact]
    public async Task LoadAsync_EarlierLoadForSameRunFailsFirst_KeepsNewerFailure()
    {
        var runId = Guid.NewGuid();
        var key = runId.ToString();
        var firstStatus = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondStatus = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _runner.Enqueue(firstStatus.Task);
        _runner.Enqueue(secondStatus.Task);

        var earlier = Coordinator.LoadAsync(key);
        var later = Coordinator.LoadAsync(key);
        Assert.Single(_runner.Invocations);

        firstStatus.SetResult(CliResult(AgentCliCompletion.Exited, 4, StatusReply(runId, Guid.NewGuid(), ok: false,
            error: """{"code":"StateMissing","message":"Missing run"}""")));
        Assert.Null(await earlier.WaitAsync(TestTimeout));

        secondStatus.SetResult(CliResult(AgentCliCompletion.TimedOut));
        Assert.Null(await later.WaitAsync(TestTimeout));
        var failure = Assert.IsType<AgentCliFailure>(Coordinator.GetLoadFailure(key));
        Assert.Equal("The agent request timed out.", failure.Sentence);
        Assert.Same(failure, Coordinator.LastLoadFailure);
    }

    /// <summary>Clears a preceding timeout when the queued read returns fresh data for the same run.</summary>
    [Fact]
    public async Task LoadAsync_QueuedReadSucceedsAfterTimeout_ClearsRunFailure()
    {
        var (runId, revisionId) = WriteRun(_root, Services, AgentMode.Tune);
        var key = runId.ToString();
        var firstStatus = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondStatus = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _runner.Enqueue(firstStatus.Task);
        _runner.Enqueue(secondStatus.Task);

        var first = Coordinator.LoadAsync(key);
        var second = Coordinator.LoadAsync(key);
        Assert.Single(_runner.Invocations);
        Assert.False(second.IsCompleted);

        firstStatus.SetResult(CliResult(AgentCliCompletion.TimedOut));
        Assert.Null(await first.WaitAsync(TestTimeout));

        secondStatus.SetResult(CliResult(AgentCliCompletion.Exited, 0, StatusReply(runId, revisionId)));
        var snapshot = await second.WaitAsync(TestTimeout);

        Assert.NotNull(snapshot);
        Assert.Equal("Island", Assert.Single(snapshot.Deck).Name);
        Assert.Same(snapshot, Coordinator.GetSnapshot(key));
        Assert.Null(Coordinator.GetLoadFailure(key));
    }

    /// <summary>Returns the updated deck and retains it with the stale marks after a queued timeout.</summary>
    [Fact]
    public async Task LoadAsync_WaitingReadTimesOut_KeepsUpdatedDeckAndFailure()
    {
        var (runId, revisionId) = WriteRun(_root, Services, AgentMode.Tune);
        var key = runId.ToString();
        var reply = StatusReply(runId, revisionId);
        var pending = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _runner.Enqueue(CliResult(AgentCliCompletion.Exited, 0, reply));
        _runner.Enqueue(pending.Task);
        _runner.Enqueue(CliResult(AgentCliCompletion.TimedOut));
        Assert.NotNull(await Coordinator.LoadAsync(key));

        var older = Coordinator.LoadAsync(key);
        var newer = Coordinator.LoadAsync(key);
        Assert.Equal(2, _runner.Invocations.Count);
        pending.SetResult(CliResult(AgentCliCompletion.Exited, 0,
            reply.Replace("Island", "Updated Island", StringComparison.Ordinal)));
        var updated = await older.WaitAsync(TestTimeout);

        Assert.NotNull(updated);
        Assert.Equal("Updated Island", Assert.Single(updated.Deck).Name);
        Assert.Same(updated, await newer.WaitAsync(TestTimeout));
        Assert.Same(updated, Coordinator.GetSnapshot(key));
        Assert.NotNull(Coordinator.GetStaleSince(key));
        var failure = Assert.IsType<AgentCliFailure>(Coordinator.GetLoadFailure(key));
        Assert.Equal("The agent request timed out.", failure.Sentence);
        Assert.Same(failure, Coordinator.LastLoadFailure);
    }

    /// <summary>Keeps the cached revisions and their stale mark after a queued read finds unreadable history.</summary>
    [Fact]
    public async Task LoadAsync_WaitingReadFindsUnreadableHistory_KeepsCachedRevisionsMarkedStale()
    {
        var (runId, revisionId) = WriteRun(_root, Services, AgentMode.Tune);
        var key = runId.ToString();
        var reply = CliResult(AgentCliCompletion.Exited, 0, StatusReply(runId, revisionId));
        var olderStatus = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var newerStatus = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _runner.Enqueue(olderStatus.Task);
        _runner.Enqueue(newerStatus.Task);

        var older = Coordinator.LoadAsync(key);
        var newer = Coordinator.LoadAsync(key);
        Assert.Single(_runner.Invocations);
        olderStatus.SetResult(reply);
        var previous = await older.WaitAsync(TestTimeout);
        Assert.NotNull(previous);
        Assert.NotEmpty(previous.Revisions);

        File.WriteAllText(StatePath(_root, runId), "garbage");
        newerStatus.SetResult(reply);
        var cached = await newer.WaitAsync(TestTimeout);
        Assert.NotNull(cached);
        Assert.Equal(2, _runner.Invocations.Count);
        Assert.Same(cached, Coordinator.GetSnapshot(key));
        Assert.Equal(previous.Revisions.ToArray(), cached.Revisions.ToArray());
        Assert.NotNull(Coordinator.GetStaleSince(key));
        Assert.True(Services.GetRequiredService<AgentWorkbenchReadStatus>().IsStale(runId, AgentRunService.HistoryKind));
    }

    /// <summary>Preserves the history failure when the status refresh after an observation times out.</summary>
    [Fact]
    public async Task LoadAsync_ObservationWhileHistoryUnreadable_KeepsHistoryFailure()
    {
        var (runId, revisionId) = WriteRun(_root, Services, AgentMode.Tune);
        var key = runId.ToString();
        MakeHistoryUnreadable(runId);
        var refresh = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var reply = StatusReply(runId, revisionId)
            .Replace("2026-12-11T16:05:00+00:00", "9999-12-31T00:00:00Z", StringComparison.Ordinal);
        _runner.Enqueue(CliResult(AgentCliCompletion.Exited, 0, reply));
        _runner.Enqueue(refresh.Task);
        Assert.NotNull(await Coordinator.LoadAsync(key));
        var failures = Coordinator.GetRevisionFailures(key);
        Assert.NotNull(failures.History);

        var observation = Coordinator.ObserveAsync(new AgentObserveRequest
        {
            RunId = runId,
            RevisionId = revisionId,
            Tool = AgentObservationTool.CommanderCategories
        });
        Assert.Equal(2, _runner.Invocations.Count);
        Assert.Equal(failures, Coordinator.GetRevisionFailures(key));

        refresh.SetResult(CliResult(AgentCliCompletion.TimedOut));
        await observation.WaitAsync(TestTimeout);
        Assert.Equal(failures, Coordinator.GetRevisionFailures(key));
    }

    private void MakeHistoryUnreadable(Guid runId)
    {
        var statePath = StatePath(_root, runId);
        foreach (var path in Directory.GetFiles(Path.GetDirectoryName(statePath)!, "*", SearchOption.AllDirectories))
        {
            if (path != statePath)
            {
                File.WriteAllText(path, "garbage");
            }
        }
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
