using System.Data.Common;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Storage;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.Harvest;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using Xunit;

namespace DeckFlow.Web.Tests.Integration;

public sealed class BoardRoleSummaryMaintenancePostgresTests(PostgresContainerFixture fixture)
    : IClassFixture<PostgresContainerFixture>
{
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(30);
    private const HarvestMaintenanceOperation Rebuild = HarvestMaintenanceOperation.RebuildBoardRoleSummary;

    [PostgresTheory]
    [InlineData("harvest")]
    [InlineData("maintenance")]
    [InlineData("rebuild")]
    [InlineData("advisory")]
    public async Task RebuildAdmission_RecordsConflictsWithoutReplacingActiveRun(string conflict)
    {
        await using var test = await CreateHarnessAsync();
        BoardRoleSummaryBuildHandle? external = null;
        switch (conflict)
        {
            case "harvest":
                await test.HarvestRuns.InsertQueuedAsync(HarvestRunKind.Url, 0, "https://archidekt.com/decks/12345",
                    DateTimeOffset.UtcNow, HarvestTriggerSource.Manual);
                break;
            case "maintenance":
                Assert.Equal(HarvestMaintenanceStartResult.Started, await test.Runner.TryStartAsync(HarvestMaintenanceOperation.Backfill));
                break;
            case "rebuild":
                Assert.Equal(HarvestMaintenanceStartResult.Started, await test.Runner.TryStartAsync(Rebuild));
                Assert.Equal(HarvestMaintenanceStartResult.AlreadyActive, await test.Runner.TryStartAsync(HarvestMaintenanceOperation.Backfill));
                break;
            case "advisory":
                external = Assert.IsType<BoardRoleSummaryBuildHandle>(await test.RebuildStore.BeginAsync(default));
                break;
        }

        await using var externalReservation = external;
        var active = test.Runner.GetStatus();
        var controller = test.Controller();
        Assert.IsType<RedirectToActionResult>(await controller.MaintenanceRebuildBoardRoleSummary(true));
        var build = Assert.Single(await test.RebuildStore.GetRecentBuildsAsync(10, default));
        Assert.Equal(BoardRoleSummaryBuildStatus.Rejected, build.Status);
        Assert.Equal(build.ErrorText, AdminHarvestControllerTests.Banner(controller));
        Assert.Equal(active, test.Runner.GetStatus());
        Assert.Equal(1L, await test.ScalarAsync("""
            SELECT COUNT(*) FROM harvest_maintenance_runs AS run
            JOIN board_role_summary_builds AS build ON build.maintenance_run_id = run.run_id
            WHERE run.state = 'Refused' AND build.status = 'Rejected' AND run.refusal_reason = build.error_text
            """));

        var visible = await test.Runner.GetStatusAsync();
        Assert.Equal(active.IsRunning ? active.RunId : build.MaintenanceRunId, visible.RunId);
    }

    [PostgresFact]
    public async Task RefusedRebuild_WhenRejectedRecordFails_RollsBackRun()
    {
        await using var test = await CreateHarnessAsync();
        var refused = new HarvestMaintenanceStatus
        {
            RunId = Guid.NewGuid(),
            Operation = Rebuild,
            State = HarvestMaintenanceRunState.Refused,
            StartedUtc = DateTimeOffset.UtcNow,
            RefusalReason = "Busy."
        };

        await Assert.ThrowsAsync<InvalidOperationException>(() => test.Runs.InsertRefusedRebuildAsync(
            refused, (_, _) => throw new InvalidOperationException("Rejected record failed.")));
        Assert.Null(await test.Runs.GetLatestAsync());
    }

    [PostgresFact]
    public async Task AdmissionLock_PausedRebuildReservationBlocksManualHarvestAndUrl()
    {
        await using var test = await CreateHarnessAsync();
        var atInsert = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowInsert = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        test.ObservedRuns.BeforeInsert = async () =>
        {
            atInsert.TrySetResult();
            await allowInsert.Task.WaitAsync(TestTimeout);
        };

        var rebuildStart = test.Runner.TryStartAsync(Rebuild);
        try
        {
            await atInsert.Task.WaitAsync(TestTimeout);
            var queueController = test.Controller();
            var urlController = test.Controller();
            var queue = queueController.RunNow("update", 0, default);
            var url = urlController.SubmitUrl("https://archidekt.com/decks/12345", default);
            Assert.False(queue.IsCompleted);
            Assert.False(url.IsCompleted);

            allowInsert.SetResult();
            Assert.Equal(HarvestMaintenanceStartResult.Started, await rebuildStart.WaitAsync(TestTimeout));
            await Task.WhenAll(queue, url).WaitAsync(TestTimeout);
            Assert.Contains("rebuild is active", AdminHarvestControllerTests.Banner(queueController), StringComparison.Ordinal);
            Assert.Contains("rebuild is active", AdminHarvestControllerTests.Banner(urlController), StringComparison.Ordinal);
            Assert.Null(await test.HarvestRuns.GetActiveAsync());
        }
        finally
        {
            allowInsert.TrySetResult();
            await rebuildStart.WaitAsync(TestTimeout);
        }
    }

    [PostgresFact]
    public async Task StopBeforeDispatch_CancelsReservedBuildAndReleasesLock()
    {
        await using var test = await CreateHarnessAsync();
        Assert.Equal(HarvestMaintenanceStartResult.Started, await test.Runner.TryStartAsync(Rebuild));
        Assert.True(test.Runner.RequestStop());
        await test.StartRunnerAsync();

        var terminal = await test.ObservedRuns.Terminal.Task.WaitAsync(TestTimeout);
        Assert.Equal(HarvestMaintenanceRunState.Stopped, terminal.State);
        var build = Assert.Single(await test.RebuildStore.GetRecentBuildsAsync(10, default));
        Assert.Equal(BoardRoleSummaryBuildStatus.Cancelled, build.Status);
        Assert.Equal(terminal.RunId, build.MaintenanceRunId);
        await using var next = Assert.IsType<BoardRoleSummaryBuildHandle>(await test.RebuildStore.BeginAsync(default));
    }

    [PostgresTheory]
    [InlineData("normal")]
    [InlineData("stop")]
    [InlineData("exception")]
    [InlineData("lost-response")]
    public async Task OperatorPost_PublishesAndCommittedOutcomeWins(string disposition)
    {
        await using var test = await CreateHarnessAsync();
        test.Rebuild.AfterPublish = outcome =>
        {
            if (disposition == "stop") Assert.True(test.Runner.RequestStop());
            if (disposition == "exception") throw new InvalidOperationException("Exception after commit.");
            return disposition == "lost-response" ? outcome with { Record = null } : outcome;
        };
        await test.StartRunnerAsync();

        var controller = test.Controller();
        Assert.IsType<RedirectToActionResult>(await controller.MaintenanceRebuildBoardRoleSummary(true));
        Assert.Contains("started", AdminHarvestControllerTests.Banner(controller), StringComparison.Ordinal);
        var terminal = await test.ObservedRuns.Terminal.Task.WaitAsync(TestTimeout);
        Assert.Equal(HarvestMaintenanceRunState.Finished, terminal.State);
        Assert.Equal(1L, await test.ScalarAsync("""
            SELECT COUNT(*) FROM board_role_summary_current AS current
            JOIN board_role_summary_builds AS build ON build.build_id = current.generation
            WHERE build.status = 'Succeeded'
            """));
        var page = Assert.IsType<ViewResult>(await controller.Index());
        var model = Assert.IsType<DeckFlow.Web.Models.Admin.AdminHarvestViewModel>(page.Model);
        Assert.True(model.SupportsBoardRoleSummaryRebuild);
        var build = Assert.Single(model.RecentBoardRoleSummaryBuilds);
        Assert.Equal(terminal.RunId, build.MaintenanceRunId);
        Assert.Equal(build.RoleRows, terminal.SummaryRoleRows);
        Assert.Equal(build.PresenceRows, terminal.SummaryPresenceRows);
    }

    [PostgresFact]
    public async Task TerminalSave_UsesCompletedRunEvenWhenNewStartWinsAdmission()
    {
        await using var test = await CreateHarnessAsync();
        var terminalSave = new TaskCompletionSource<HarvestMaintenanceStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowSave = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        test.ObservedRuns.BeforeSave = async status =>
        {
            if (status.State != HarvestMaintenanceRunState.Finished || !terminalSave.TrySetResult(status)) return;
            await allowSave.Task.WaitAsync(TestTimeout);
        };

        await test.StartRunnerAsync();
        Assert.Equal(HarvestMaintenanceStartResult.Started, await test.Runner.TryStartAsync(Rebuild));
        try
        {
            var first = await terminalSave.Task.WaitAsync(TestTimeout);
            Assert.Equal(HarvestMaintenanceStartResult.Started, await test.Runner.TryStartAsync(Rebuild));
            var second = test.Runner.GetStatus();
            Assert.NotEqual(first.RunId, second.RunId);
            Assert.Equal(HarvestMaintenanceRunState.Starting, second.State);

            allowSave.SetResult();
            Assert.Equal(first.RunId, (await test.ObservedRuns.Terminal.Task.WaitAsync(TestTimeout)).RunId);
            Assert.Equal(1L, await test.ScalarAsync($"""
                SELECT COUNT(*) FROM harvest_maintenance_runs WHERE run_id = '{first.RunId}' AND state = 'Finished'
                """));
        }
        finally
        {
            allowSave.TrySetResult();
        }
    }

    /// <summary>Verifies startup initializes the summary schema before reconciling maintenance runs.</summary>
    [PostgresFact]
    public async Task StartupRecovery_InitializesSummarySchemaOnPreSummaryDatabase()
    {
        await using var test = await CreateHarnessAsync(initializeSummary: false);
        const string summaryTableCountSql = "SELECT COUNT(*) FROM pg_tables WHERE schemaname = 'public' AND tablename LIKE 'board_role_summary_%'";
        Assert.Equal(0L, await test.ScalarAsync(summaryTableCountSql));
        var run = new HarvestMaintenanceStatus
        {
            RunId = Guid.NewGuid(),
            Operation = Rebuild,
            State = HarvestMaintenanceRunState.Running,
            StartedUtc = DateTimeOffset.UtcNow
        };
        await test.Runs.InsertAsync(run);

        var restarted = await RecoverOnRestartAsync(test.Connection, test.RebuildStore);

        Assert.Equal(4L, await test.ScalarAsync(summaryTableCountSql));
        var restored = Assert.IsType<HarvestMaintenanceStatus>(await restarted.GetLatestAsync());
        Assert.Equal(run.RunId, restored.RunId);
        Assert.Equal(HarvestMaintenanceRunState.Interrupted, restored.State);
    }

    /// <summary>Verifies startup restores the run state and row counts after a committed rebuild.</summary>
    [PostgresTheory]
    [InlineData(HarvestMaintenanceRunState.Starting)]
    [InlineData(HarvestMaintenanceRunState.Running)]
    [InlineData(HarvestMaintenanceRunState.Stopped)]
    [InlineData(HarvestMaintenanceRunState.Failed)]
    public async Task StartupRecovery_CommittedBuildRepairsRun(HarvestMaintenanceRunState preCrashState)
    {
        await using var test = await CreateHarnessAsync();
        var startedUtc = DateTimeOffset.UtcNow;
        var firstRunId = Guid.NewGuid();
        var secondRunId = Guid.NewGuid();

        await ExecuteAdminAsync(test.Connection.ConnectionString, """
            INSERT INTO cards (id, normalized_card_name, display_name)
                VALUES (1, 'sol ring', 'Sol Ring'), (2, 'arcane signet', 'Arcane Signet');
            INSERT INTO deck_queue (id, deck_id, inserted_utc, processed) VALUES (1, '1', now(), 1);
            INSERT INTO sources (id, source, deck_queue_id) VALUES (1, 'archidekt_live:1', 1);
            INSERT INTO card_deck_totals (source_id, card_id, board, deck_count, last_seen_utc)
                VALUES (1, 1, 'mainboard', 1, now());
            INSERT INTO card_category_observations (source_id, card_id, card_name, category, board, deck_count, count, last_seen_utc)
                VALUES (1, 1, 'Sol Ring', 'Ramp', 'mainboard', 1, 1, now()),
                       (1, 1, 'Sol Ring', 'Draw', 'mainboard', 1, 1, now()),
                       (1, 1, 'Sol Ring', 'Removal', 'mainboard', 1, 1, now());
            """);
        var first = await CommitBuildAsync(firstRunId, startedUtc);
        Assert.Equal((3L, 1L), (first.RoleRows, first.PresenceRows));

        await ExecuteAdminAsync(test.Connection.ConnectionString, """
            INSERT INTO card_deck_totals (source_id, card_id, board, deck_count, last_seen_utc)
                VALUES (1, 2, 'mainboard', 1, now());
            INSERT INTO card_category_observations (source_id, card_id, card_name, category, board, deck_count, count, last_seen_utc)
                VALUES (1, 2, 'Arcane Signet', 'Ramp', 'mainboard', 1, 1, now()),
                       (1, 2, 'Arcane Signet', 'Draw', 'mainboard', 1, 1, now());
            """);
        var second = await CommitBuildAsync(secondRunId, startedUtc.AddMinutes(-1));
        Assert.Equal((5L, 2L), (second.RoleRows, second.PresenceRows));
        Assert.Equal(secondRunId, Assert.Single(await test.RebuildStore.GetRecentBuildsAsync(1, default)).MaintenanceRunId);

        var singleConnectionPool = new NpgsqlConnectionStringBuilder(test.Connection.ConnectionString)
        {
            Pooling = true,
            MaxPoolSize = 1,
            Timeout = 5
        };
        var connection = new RelationalDatabaseConnection(RelationalDatabaseProvider.Postgres, singleConnectionPool.ConnectionString);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var rebuild = new CategoryKnowledgeStore(Path.GetTempPath(), cache, connectionInfo: connection);
        var restarted = await RecoverOnRestartAsync(connection, rebuild);
        using var runner = new HarvestMaintenanceRunner(new FakeCategoryKnowledgeStore(), restarted,
            NullLogger<HarvestMaintenanceRunner>.Instance, rebuild: rebuild);

        // The newest run has the older build, so selecting the latest build would return the wrong counts.
        await AssertRestoredAsync(first);

        // Make the other run the one selected by the admin status query.
        await ExecuteAdminAsync(test.Connection.ConnectionString,
            $"UPDATE harvest_maintenance_runs SET started_utc = started_utc - INTERVAL '2 minutes' WHERE run_id = '{firstRunId}'");
        await AssertRestoredAsync(second);

        async Task<BoardRoleSummaryBuildRecord> CommitBuildAsync(Guid runId, DateTimeOffset runStartedUtc)
        {
            await test.Runs.InsertAsync(new HarvestMaintenanceStatus
            {
                RunId = runId,
                Operation = Rebuild,
                State = preCrashState,
                StartedUtc = runStartedUtc
            });
            await using var handle = Assert.IsType<BoardRoleSummaryBuildHandle>(await test.RebuildStore.BeginAsync(default));
            var result = await test.RebuildStore.RunMaintenanceAsync(handle, runId, (_, _) => Task.CompletedTask, default);
            var committed = Assert.IsType<BoardRoleSummaryBuildRecord>(result.Record);
            Assert.Equal(BoardRoleSummaryBuildStatus.Succeeded, committed.Status);
            Assert.Equal(runId, committed.MaintenanceRunId);
            return committed;
        }

        async Task AssertRestoredAsync(BoardRoleSummaryBuildRecord committed)
        {
            var restored = await runner.GetStatusAsync().WaitAsync(TestTimeout);
            Assert.Equal(committed.MaintenanceRunId, restored.RunId);
            Assert.Equal(HarvestMaintenanceRunState.Finished, restored.State);
            Assert.Equal(committed.RoleRows, restored.SummaryRoleRows);
            Assert.Equal(committed.PresenceRows, restored.SummaryPresenceRows);
        }
    }

    [PostgresFact]
    public async Task Status_PrefersNewestInterruptedRunOverNewerRefusal()
    {
        await using var test = await CreateHarnessAsync();
        var interrupted = new HarvestMaintenanceStatus
        {
            RunId = Guid.NewGuid(),
            Operation = Rebuild,
            State = HarvestMaintenanceRunState.Interrupted,
            StartedUtc = DateTimeOffset.UtcNow.AddMinutes(-5)
        };
        await test.Runs.InsertAsync(interrupted);
        await using var external = Assert.IsType<BoardRoleSummaryBuildHandle>(await test.RebuildStore.BeginAsync(default));
        Assert.NotNull((await test.Runner.TryStartAsync(Rebuild)).RefusalReason);
        Assert.Equal(interrupted.RunId, (await test.Runner.GetStatusAsync()).RunId);
    }

    [PostgresFact]
    public async Task RebuildHeartbeats_RefreshTimestampWithUnchangedRangeCounts()
    {
        await using var test = await CreateHarnessAsync();
        var phaseReached = new TaskCompletionSource<HarvestMaintenanceStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowPublish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        test.Rebuild.AfterHeartbeat = async (progress, token) =>
        {
            if (progress.Phase == "Accumulate archived roles") test.Clock.Advance(TimeSpan.FromMinutes(3));
            if (progress.Phase != "Accumulate archived presence") return;
            phaseReached.TrySetResult(test.Runner.GetStatus());
            await allowPublish.Task.WaitAsync(TestTimeout, token);
        };

        await test.StartRunnerAsync();
        Assert.Equal(HarvestMaintenanceStartResult.Started, await test.Runner.TryStartAsync(Rebuild));
        try
        {
            var status = await phaseReached.Task.WaitAsync(TestTimeout);
            Assert.Equal(0, status.RebuildProgress?.RangesDone);
            Assert.Equal(test.Clock.GetUtcNow(), status.LastProgressUtc);
            Assert.Equal("running", HarvestMaintenanceStatusText.Describe(status, test.Clock.GetUtcNow().AddMinutes(3)).State);
        }
        finally
        {
            allowPublish.TrySetResult();
        }
        Assert.Equal(HarvestMaintenanceRunState.Finished, (await test.ObservedRuns.Terminal.Task.WaitAsync(TestTimeout)).State);
    }

    [PostgresFact]
    public async Task Nightly_DefaultOffThenStartupCatchupAndDuplicateTick()
    {
        await using var test = await CreateHarnessAsync();
        using var disabled = test.Schedule(new BoardRoleSummaryScheduleOptions());
        await disabled.TickAsync(default);
        Assert.Null(await test.Runs.GetLatestAsync());

        await test.StartRunnerAsync();
        await test.ScheduleStore(new()).SaveAsync(true, 3, test.Clock.GetUtcNow().AddHours(-3));
        using var enabled = test.Schedule(new BoardRoleSummaryScheduleOptions());
        await enabled.StartAsync(default);
        try
        {
            Assert.Equal(HarvestMaintenanceRunState.Finished, (await test.ObservedRuns.Terminal.Task.WaitAsync(TestTimeout)).State);
            await enabled.StopAsync(default);
            await enabled.TickAsync(default);
            Assert.Single(await test.RebuildStore.GetRecentBuildsAsync(10, default));
        }
        finally
        {
            await enabled.StopAsync(default);
        }
    }

    /// <summary>Verifies that enabling a schedule filters out slots at or before the change.</summary>
    [PostgresFact]
    public async Task Nightly_EnableBetweenTicksAfterTodaysHour_WaitsForNextSlot()
    {
        await using var test = await CreateHarnessAsync();
        await test.StartRunnerAsync();
        using var schedule = test.Schedule(new());

        await schedule.TickAsync(default);
        Assert.Null(await test.Runs.GetLatestAsync());

        var now = test.Clock.GetUtcNow();
        await test.ScheduleStore(new()).SaveAsync(true, 3, now);
        await schedule.TickAsync(default);
        Assert.Null(await test.Runs.GetLatestAsync());

        var nextSlot = now.UtcDateTime.Date.AddDays(1).AddHours(3);
        test.Clock.Advance(nextSlot - now.UtcDateTime - TimeSpan.FromMinutes(1));
        await schedule.TickAsync(default);
        Assert.Null(await test.Runs.GetLatestAsync());

        test.Clock.Advance(TimeSpan.FromMinutes(1));
        await schedule.TickAsync(default);
        Assert.Equal(HarvestMaintenanceRunState.Finished, (await test.ObservedRuns.Terminal.Task.WaitAsync(TestTimeout)).State);
    }

    [PostgresFact]
    public async Task Nightly_DisableDuringRebuild_LetsItFinishWithoutStartingAnother()
    {
        await using var test = await CreateHarnessAsync();
        var rebuildRunning = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowFinish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        test.Rebuild.BeforeRun = async token =>
        {
            rebuildRunning.TrySetResult();
            await allowFinish.Task.WaitAsync(TestTimeout, token);
        };

        await test.StartRunnerAsync();
        var store = test.ScheduleStore(new());
        await store.SaveAsync(true, 3, test.Clock.GetUtcNow().AddHours(-3));
        using var schedule = test.Schedule(new());
        await schedule.TickAsync(default);
        try
        {
            await rebuildRunning.Task.WaitAsync(TestTimeout);
            var running = test.Runner.GetStatus();
            Assert.Equal(HarvestMaintenanceRunState.Running, running.State);

            await store.SaveAsync(false, 3, test.Clock.GetUtcNow());
            await schedule.TickAsync(default);

            var stillRunning = test.Runner.GetStatus();
            Assert.Equal(running.RunId, stillRunning.RunId);
            Assert.Equal(HarvestMaintenanceRunState.Running, stillRunning.State);
        }
        finally
        {
            allowFinish.TrySetResult();
        }

        var finished = await test.ObservedRuns.Terminal.Task.WaitAsync(TestTimeout);
        Assert.Equal(HarvestMaintenanceRunState.Finished, finished.State);
        test.Clock.Advance(TimeSpan.FromDays(1));
        await schedule.TickAsync(default);
        Assert.Equal(finished.RunId, (await test.Runs.GetLatestAsync())?.RunId);
        Assert.Equal(BoardRoleSummaryBuildStatus.Succeeded,
            Assert.Single(await test.RebuildStore.GetRecentBuildsAsync(10, default)).Status);
    }

    [PostgresFact]
    public async Task Nightly_RetriesAfterRefusalDelay()
    {
        await using var test = await CreateHarnessAsync();
        using var schedule = test.Schedule(new BoardRoleSummaryScheduleOptions { Enabled = true, RetryDelayMinutes = 15 });
        var harvest = await test.HarvestRuns.InsertQueuedAsync(HarvestRunKind.Bulk, 3600, null, DateTimeOffset.UtcNow, HarvestTriggerSource.Manual);
        await schedule.TickAsync(default);
        Assert.Equal(BoardRoleSummaryBuildStatus.Rejected, Assert.Single(await test.RebuildStore.GetRecentBuildsAsync(10, default)).Status);

        await test.HarvestRuns.UpdateStateAsync(harvest, HarvestRunState.Succeeded, null, DateTimeOffset.UtcNow, 0, 0, null);
        test.Clock.Advance(TimeSpan.FromMinutes(14));
        await schedule.TickAsync(default);
        Assert.Single(await test.RebuildStore.GetRecentBuildsAsync(10, default));

        test.Clock.Advance(TimeSpan.FromMinutes(1));
        await test.StartRunnerAsync();
        await schedule.TickAsync(default);
        Assert.Equal(HarvestMaintenanceRunState.Finished, (await test.ObservedRuns.Terminal.Task.WaitAsync(TestTimeout)).State);
        Assert.Equal(2, (await test.RebuildStore.GetRecentBuildsAsync(10, default)).Count);
    }

    [PostgresFact]
    public async Task Nightly_ManualPublishBetweenDueCheckAndAdmissionDoesNotRebuild()
    {
        await using var test = await CreateHarnessAsync();
        var checkedDue = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowManualPublish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        test.Rebuild.AfterLatestSuccessRead = () => checkedDue.TrySetResult();
        test.Rebuild.BeforeRun = token => allowManualPublish.Task.WaitAsync(TestTimeout, token);
        using var schedule = test.Schedule(new BoardRoleSummaryScheduleOptions { Enabled = true });

        await test.StartRunnerAsync();
        Assert.IsType<RedirectToActionResult>(await test.Controller().MaintenanceRebuildBoardRoleSummary(true));

        Task tick;
        using (await test.Admission.EnterAsync(default))
        {
            tick = schedule.TickAsync(default);
            await checkedDue.Task.WaitAsync(TestTimeout);
            allowManualPublish.SetResult();
            Assert.Equal(HarvestMaintenanceRunState.Finished, (await test.ObservedRuns.Terminal.Task.WaitAsync(TestTimeout)).State);
        }

        await tick.WaitAsync(TestTimeout);
        Assert.Single(await test.RebuildStore.GetRecentBuildsAsync(10, default));
        Assert.Equal(HarvestMaintenanceRunState.Finished, test.Runner.GetStatus().State);
        Assert.Equal(1L, await test.ScalarAsync("SELECT COUNT(*) FROM harvest_maintenance_runs"));
    }

    private static async Task<HarvestMaintenanceRunStore> RecoverOnRestartAsync(
        RelationalDatabaseConnection connection, IBoardRoleSummaryMaintenance rebuild)
    {
        var runs = new HarvestMaintenanceRunStore(connection, NullLogger<HarvestMaintenanceRunStore>.Instance);
        using var services = new ServiceCollection()
            .AddSingleton<IHarvestMaintenanceRunStore>(runs)
            .AddSingleton<IBoardRoleSummaryMaintenance>(rebuild)
            .AddSingleton(new CategoryKnowledgeRepository(connection))
            .BuildServiceProvider();
        await Program.RecoverHarvestMaintenanceAsync(services);
        return runs;
    }

    private async Task<Harness> CreateHarnessAsync(bool initializeSummary = true)
    {
        var admin = await fixture.GetConnectionStringOrSkipAsync();
        var name = $"df_summary_{Guid.NewGuid():N}";
        await ExecuteAdminAsync(admin, $"CREATE DATABASE {name}");
        var connectionString = new NpgsqlConnectionStringBuilder(admin) { Database = name }.ConnectionString;
        var test = new Harness(admin, name, connectionString);
        try
        {
            await test.Runs.EnsureSchemaAsync();
            await test.HarvestRuns.EnsureSchemaAsync();
            if (initializeSummary) await test.Repository.EnsureSchemaAsync();
            return test;
        }
        catch
        {
            await test.DisposeAsync();
            throw;
        }
    }

    private static async Task ExecuteAdminAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private sealed class Harness : IAsyncDisposable
    {
        private readonly string _admin;
        private readonly string _name;
        private readonly string _connectionString;
        private readonly MemoryCache _cache = new(new MemoryCacheOptions());
        private bool _runnerStarted;

        public Harness(string admin, string name, string connectionString)
        {
            _admin = admin;
            _name = name;
            _connectionString = connectionString;
            Connection = new RelationalDatabaseConnection(RelationalDatabaseProvider.Postgres, connectionString);
            Repository = new CategoryKnowledgeRepository(Connection);
            Runs = new HarvestMaintenanceRunStore(Connection, NullLogger<HarvestMaintenanceRunStore>.Instance);
            HarvestRuns = new HarvestRunStore(Connection);
            RebuildStore = new CategoryKnowledgeStore(Path.GetTempPath(), _cache, connectionInfo: Connection);
            Rebuild = new ObservedRebuild(RebuildStore);
            ObservedRuns = new ObservedRunStore(Runs);
            Runner = new HarvestMaintenanceRunner(new FakeCategoryKnowledgeStore(), ObservedRuns,
                NullLogger<HarvestMaintenanceRunner>.Instance, Clock.GetUtcNow, admission: Admission, harvestRuns: HarvestRuns, rebuild: Rebuild);
        }

        public RelationalDatabaseConnection Connection { get; }
        public CategoryKnowledgeRepository Repository { get; }
        public CategoryKnowledgeStore RebuildStore { get; }
        public ObservedRebuild Rebuild { get; }
        public HarvestMaintenanceRunStore Runs { get; }
        public ObservedRunStore ObservedRuns { get; }
        public HarvestRunStore HarvestRuns { get; }
        public HarvestMaintenanceRunner Runner { get; }
        public HarvestAdmissionLock Admission { get; } = new();
        public MutableClock Clock { get; } = new();

        public DeckFlow.Web.Controllers.Admin.AdminHarvestController Controller()
            => AdminHarvestControllerTests.Build(new FakeCategoryKnowledgeStore(), runStore: HarvestRuns,
                maintenanceRunner: Runner, admission: Admission, rebuild: RebuildStore, boardRoleScheduleStore: ScheduleStore(new()));

        public BoardRoleSummaryScheduleStore ScheduleStore(BoardRoleSummaryScheduleOptions options)
            => new(Connection, options);

        public BoardRoleSummaryScheduleService Schedule(BoardRoleSummaryScheduleOptions options)
            => new(Options.Create(options), ScheduleStore(options), Rebuild, Runner,
                NullLogger<BoardRoleSummaryScheduleService>.Instance, Clock);

        public async Task StartRunnerAsync()
        {
            await Runner.StartAsync(default);
            _runnerStarted = true;
        }

        public async Task<long> ScalarAsync(string sql)
        {
            await using var connection = new NpgsqlConnection(_connectionString);
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand(sql, connection);
            return (long)(await command.ExecuteScalarAsync())!;
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                Runner.RequestStop();
                if (!_runnerStarted && Runner.GetStatus().IsRunning) await StartRunnerAsync();
                await Runner.StopAsync(default).WaitAsync(TestTimeout);
            }
            finally
            {
                Runner.Dispose();
                _cache.Dispose();
                await ExecuteAdminAsync(_admin, $"DROP DATABASE IF EXISTS {_name} WITH (FORCE)");
            }
        }
    }

    private sealed class MutableClock : TimeProvider
    {
        private long _ticks = InitialTime().Ticks;

        private static DateTime InitialTime()
        {
            var now = DateTime.UtcNow;
            var slot = now.Date.AddHours(3);
            if (now < slot) slot = slot.AddDays(-1);
            return slot.AddHours(2);
        }
        public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref _ticks), TimeSpan.Zero);
        public void Advance(TimeSpan duration) => Interlocked.Add(ref _ticks, duration.Ticks);
    }

    private sealed class ObservedRebuild(IBoardRoleSummaryMaintenance inner) : IBoardRoleSummaryMaintenance
    {
        public Func<CancellationToken, Task>? BeforeRun { get; set; }
        public Func<BoardRoleSummaryBuildOutcome, BoardRoleSummaryBuildOutcome>? AfterPublish { get; set; }
        public Func<BoardRoleSummaryBuildProgress, CancellationToken, Task>? AfterHeartbeat { get; set; }
        public Action? AfterLatestSuccessRead { get; set; }

        public bool IsSupported => inner.IsSupported;
        public Task<BoardRoleSummaryBuildHandle?> BeginAsync(CancellationToken cancellationToken) => inner.BeginAsync(cancellationToken);
        public async Task<BoardRoleSummaryBuildOutcome> RunMaintenanceAsync(BoardRoleSummaryBuildHandle handle, Guid runId,
            Func<BoardRoleSummaryBuildProgress, CancellationToken, Task> heartbeat, CancellationToken cancellationToken)
        {
            if (BeforeRun is not null) await BeforeRun(cancellationToken);
            var outcome = await inner.RunMaintenanceAsync(handle, runId, async (progress, token) =>
            {
                await heartbeat(progress, token);
                if (AfterHeartbeat is not null) await AfterHeartbeat(progress, token);
            }, cancellationToken);
            return AfterPublish?.Invoke(outcome) ?? outcome;
        }

        public Task<BoardRoleSummaryBuildOutcome> CancelAsync(BoardRoleSummaryBuildHandle handle, Guid runId) => inner.CancelAsync(handle, runId);
        public Task RecordRejectionAsync(DbTransaction transaction, Guid runId, string reason, CancellationToken cancellationToken)
            => inner.RecordRejectionAsync(transaction, runId, reason, cancellationToken);
        public Task<bool> HasSucceededAsync(Guid runId, CancellationToken cancellationToken) => inner.HasSucceededAsync(runId, cancellationToken);
        public Task<BoardRoleSummaryBuildRecord?> GetSucceededBuildAsync(Guid runId, CancellationToken cancellationToken)
            => inner.GetSucceededBuildAsync(runId, cancellationToken);

        public async Task<DateTime?> GetLatestSucceededEndUtcAsync(CancellationToken cancellationToken)
        {
            var result = await inner.GetLatestSucceededEndUtcAsync(cancellationToken);
            AfterLatestSuccessRead?.Invoke();
            return result;
        }

        public Task<BoardRoleSummaryBuildRecord?> GetLatestNonRejectedBuildAsync(CancellationToken cancellationToken)
            => inner.GetLatestNonRejectedBuildAsync(cancellationToken);

        public Task<IReadOnlyList<BoardRoleSummaryBuildRecord>> GetRecentBuildsAsync(int limit, CancellationToken cancellationToken)
            => inner.GetRecentBuildsAsync(limit, cancellationToken);
    }

    private sealed class ObservedRunStore(IHarvestMaintenanceRunStore inner) : IHarvestMaintenanceRunStore
    {
        public Func<Task>? BeforeInsert { get; set; }
        public Func<HarvestMaintenanceStatus, Task>? BeforeSave { get; set; }
        public TaskCompletionSource<HarvestMaintenanceStatus> Terminal { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task EnsureSchemaAsync(CancellationToken cancellationToken = default) => inner.EnsureSchemaAsync(cancellationToken);
        public async Task InsertAsync(HarvestMaintenanceStatus status, CancellationToken cancellationToken = default)
        {
            if (BeforeInsert is not null) await BeforeInsert();
            await inner.InsertAsync(status, cancellationToken);
        }

        public Task InsertRefusedRebuildAsync(HarvestMaintenanceStatus status, Func<DbTransaction, CancellationToken, Task> recordRejection, CancellationToken cancellationToken = default)
            => inner.InsertRefusedRebuildAsync(status, recordRejection, cancellationToken);
        /// <inheritdoc/>
        public Task ReconcileBoardRoleSummaryAsync(CancellationToken cancellationToken = default)
            => inner.ReconcileBoardRoleSummaryAsync(cancellationToken);
        public async Task SaveAsync(HarvestMaintenanceStatus status, CancellationToken cancellationToken = default)
        {
            if (BeforeSave is not null) await BeforeSave(status);
            await inner.SaveAsync(status, cancellationToken);
            if (!status.IsRunning) Terminal.TrySetResult(status);
        }

        public Task<HarvestMaintenanceStatus?> GetLatestAsync(CancellationToken cancellationToken = default) => inner.GetLatestAsync(cancellationToken);
    }
}
