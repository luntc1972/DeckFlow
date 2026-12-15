using System.Threading.Channels;
using DeckFlow.Core.Knowledge;
using DeckFlow.Web.Services;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DeckFlow.Web.Services.Harvest;

/// <summary>Runs harvest maintenance operations on a host-managed background loop.</summary>
public sealed class HarvestMaintenanceRunner : BackgroundService, IHarvestMaintenanceRunner
{
    private readonly object _lock = new();
    private readonly IHarvestJobStore _store;
    private readonly IHarvestMaintenanceRunStore _runStore;
    private readonly HarvestAdmissionLock _admission;
    private readonly IHarvestRunStore? _harvestRuns;
    private readonly IBoardRoleSummaryMaintenance? _rebuild;
    private bool _accepting = true;
    private readonly TimeSpan _persistInterval;
    private readonly TimeSpan _stopGrace;
    private bool _batchInFlight;
    private readonly ILogger<HarvestMaintenanceRunner> _logger;
    private readonly Func<DateTimeOffset> _utcNow;
    private readonly Channel<QueuedRun> _queue = Channel.CreateUnbounded<QueuedRun>();

    private sealed record QueuedRun(HarvestMaintenanceOperation Operation, Guid RunId, BoardRoleSummaryBuildHandle? Rebuild);
    private HarvestMaintenanceStatus _status = HarvestMaintenanceStatus.Idle;
    private HarvestMaintenanceStatus? _pendingStart;
    private CancellationTokenSource? _operationCts;

    /// <summary>Initializes a maintenance runner using UTC time.</summary>
    public HarvestMaintenanceRunner(
        IHarvestJobStore store, IHarvestMaintenanceRunStore runStore, ILogger<HarvestMaintenanceRunner> logger,
        HarvestAdmissionLock? admission = null, IHarvestRunStore? harvestRuns = null, IBoardRoleSummaryMaintenance? rebuild = null)
        : this(store, runStore, logger, () => DateTimeOffset.UtcNow, admission: admission, harvestRuns: harvestRuns, rebuild: rebuild)
    {
    }

    internal HarvestMaintenanceRunner(IHarvestJobStore store, IHarvestMaintenanceRunStore runStore, ILogger<HarvestMaintenanceRunner> logger, Func<DateTimeOffset> utcNow, TimeSpan? persistInterval = null, TimeSpan? stopGrace = null,
        HarvestAdmissionLock? admission = null, IHarvestRunStore? harvestRuns = null, IBoardRoleSummaryMaintenance? rebuild = null)
    {
        _store = store;
        _runStore = runStore;
        _admission = admission ?? new HarvestAdmissionLock();
        _harvestRuns = harvestRuns;
        _rebuild = rebuild;
        _persistInterval = persistInterval ?? TimeSpan.FromSeconds(15);
        _stopGrace = stopGrace ?? TimeSpan.FromSeconds(30);
        _logger = logger;
        _utcNow = utcNow;
    }

    /// <inheritdoc/>
    public Task<HarvestMaintenanceStartResult> TryStartAsync(HarvestMaintenanceOperation operation, CancellationToken cancellationToken = default)
        => TryStartAsync(operation, null, cancellationToken);

    internal Task<HarvestMaintenanceStartResult> TryStartNightlyAsync(DateTime slotUtc, CancellationToken cancellationToken)
        => TryStartAsync(HarvestMaintenanceOperation.RebuildBoardRoleSummary, slotUtc, cancellationToken);

    private async Task<HarvestMaintenanceStartResult> TryStartAsync(
        HarvestMaintenanceOperation operation, DateTime? slotUtc, CancellationToken cancellationToken)
    {
        if (operation == HarvestMaintenanceOperation.RebuildBoardRoleSummary)
            return await ReserveAsync(operation, slotUtc, null, cancellationToken).ConfigureAwait(false);

        cancellationToken.ThrowIfCancellationRequested();
        HarvestMaintenanceStatus starting;
        lock (_lock)
        {
            if (_status.IsRunning || _pendingStart is not null) return HarvestMaintenanceStartResult.AlreadyActive;

            // Publish the attempt before waiting so duplicate starts can return while the insert is in flight.
            starting = _pendingStart = CreateStartingStatus(operation);
        }

        try
        {
            return await ReserveAsync(operation, slotUtc, starting, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            lock (_lock)
            {
                if (_pendingStart?.RunId == starting.RunId) _pendingStart = null;
            }
        }
    }

    private HarvestMaintenanceStatus CreateStartingStatus(HarvestMaintenanceOperation operation) => new()
    {
        RunId = Guid.NewGuid(),
        State = HarvestMaintenanceRunState.Starting,
        Operation = operation,
        StartedUtc = _utcNow()
    };

    private async Task<HarvestMaintenanceStartResult> ReserveAsync(
        HarvestMaintenanceOperation operation, DateTime? slotUtc, HarvestMaintenanceStatus? pendingStart, CancellationToken cancellationToken)
    {
        using var admission = await _admission.EnterAsync(cancellationToken).ConfigureAwait(false);
        if (!_accepting) return HarvestMaintenanceStartResult.NotRecorded;

        var isRebuild = operation == HarvestMaintenanceOperation.RebuildBoardRoleSummary;
        if (!isRebuild)
        {
            lock (_lock)
            {
                if (_status.IsRunning) return HarvestMaintenanceStartResult.AlreadyActive;
            }
        }
        if (isRebuild && _rebuild?.IsSupported != true)
            return HarvestMaintenanceStartResult.Refused("Board-role summary rebuild requires PostgreSQL.");

        var starting = pendingStart ?? CreateStartingStatus(operation);
        BoardRoleSummaryBuildHandle? handle = null;
        try
        {
            // Browser disconnects must not erase an accepted start.
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            if (isRebuild)
            {
                if (slotUtc is { } slot && await _rebuild!.GetLatestSucceededEndUtcAsync(timeout.Token).ConfigureAwait(false) >= slot)
                    return HarvestMaintenanceStartResult.NotDue;

                var reason = await GetRebuildConflictAsync(timeout.Token).ConfigureAwait(false);
                if (reason is null)
                {
                    handle = await _rebuild!.BeginAsync(timeout.Token).ConfigureAwait(false);
                    if (handle is null) reason = "A board-role summary rebuild holds the PostgreSQL lock.";
                }
                if (reason is not null)
                {
                    var refused = starting with
                    {
                        State = HarvestMaintenanceRunState.Refused,
                        RefusalReason = reason,
                        EndedUtc = _utcNow()
                    };
                    await _runStore.InsertRefusedRebuildAsync(refused,
                        (transaction, token) => _rebuild!.RecordRejectionAsync(transaction, refused.RunId!.Value, reason, token),
                        timeout.Token).ConfigureAwait(false);
                    _logger.LogInformation("Harvest.Maintenance.Refused operation={Operation} reason={Reason}", operation, reason);
                    return HarvestMaintenanceStartResult.Refused(reason);
                }
            }

            await _runStore.InsertAsync(starting, timeout.Token).ConfigureAwait(false);
            lock (_lock)
            {
                // The worker reads the operation token under this same lock after dequeuing.
                if (!_queue.Writer.TryWrite(new QueuedRun(operation, starting.RunId!.Value, handle)))
                    throw new InvalidOperationException("The maintenance worker stopped accepting reservations.");

                _operationCts?.Dispose();
                _operationCts = new CancellationTokenSource();
                _batchInFlight = false;
                _status = isRebuild ? starting : _pendingStart!;
                if (!isRebuild) _pendingStart = null;
                if (_status.StopRequested) _operationCts.Cancel();
                handle = null;
            }
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Harvest.Maintenance.PersistFailed operation={Operation} state={State}", operation, starting.State);
            return HarvestMaintenanceStartResult.NotRecorded;
        }
        finally
        {
            if (handle is not null) await handle.DisposeAsync().ConfigureAwait(false);
        }

        _logger.LogInformation("Harvest.Maintenance.Started operation={Operation}", operation);
        return HarvestMaintenanceStartResult.Started;
    }

    private async Task<string?> GetRebuildConflictAsync(CancellationToken cancellationToken)
    {
        HarvestMaintenanceStatus status;
        lock (_lock)
        {
            // A pending ordinary start still needs admission and will recheck after acquiring the lock.
            status = _status;
        }
        if (status.IsRebuildRunning) return "A board-role summary rebuild is already running.";
        if (status.IsRunning) return "Another maintenance operation is running.";
        if (_harvestRuns is null) throw new InvalidOperationException("Rebuild admission requires the harvest run store.");
        if (await _harvestRuns.GetActiveAsync(cancellationToken).ConfigureAwait(false) is not null)
            return "A harvest run is queued or running.";
        return null;
    }

    /// <inheritdoc/>
    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        using (await _admission.EnterAsync(cancellationToken).ConfigureAwait(false))
        {
            _accepting = false;
            _queue.Writer.TryComplete();
        }
        await base.StopAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public bool RequestStop()
    {
        CancellationTokenSource cancellation;
        lock (_lock)
        {
            if (!_status.IsRunning && _pendingStart is { } pending)
            {
                _pendingStart = pending with { StopRequested = true };
                return true;
            }
            if (!_status.IsRunning || _operationCts is null) return false;
            if (_status.StopRequested) return true;
            _status = _status with { StopRequested = true };
            cancellation = _operationCts;
            if (_status.State == HarvestMaintenanceRunState.Running && _batchInFlight)
            {
                cancellation.CancelAfter(_stopGrace);
                return true;
            }
        }
        cancellation.Cancel();
        return true;
    }

    private bool StopBeforeBatch()
    {
        CancellationTokenSource? cancellation;
        lock (_lock)
        {
            if (!_status.StopRequested)
            {
                _batchInFlight = true;
                return false;
            }
            cancellation = _operationCts;
        }
        cancellation?.Cancel();
        return true;
    }

    /// <inheritdoc/>
    public HarvestMaintenanceStatus GetStatus()
    {
        lock (_lock)
        {
            return _status.IsRunning ? _status : _pendingStart ?? _status;
        }
    }

    /// <inheritdoc/>
    public async Task<HarvestMaintenanceStatus> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        var status = GetStatus();
        if (status.IsRunning) return status;
        try
        {
            var persisted = await _runStore.GetLatestAsync(cancellationToken).ConfigureAwait(false);
            status = GetStatus();
            status = status.IsRunning || persisted is null || persisted.RunId == status.RunId ||
                (status.State is not null && persisted.StartedUtc < status.StartedUtc) ||
                (persisted.State == HarvestMaintenanceRunState.Refused && status.State == HarvestMaintenanceRunState.Interrupted)
                ? status : persisted;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception) { _logger.LogWarning(exception, "Harvest.Maintenance.StatusUnavailable"); status = GetStatus(); }

        if (status is not { Operation: HarvestMaintenanceOperation.RebuildBoardRoleSummary, State: HarvestMaintenanceRunState.Finished, RunId: { } runId }
            || (status.SummaryRoleRows is not null && status.SummaryPresenceRows is not null)
            || _rebuild is not { IsSupported: true } rebuild)
        {
            return status;
        }

        try
        {
            var record = await ReadSucceededRebuildAsync(rebuild, runId, cancellationToken).ConfigureAwait(false);
            return status with { SummaryRoleRows = record.RoleRows, SummaryPresenceRows = record.PresenceRows };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Harvest.Maintenance.RebuildStatusCountsUnavailable RunId={RunId}", runId);
            return status;
        }
    }

    // Why: a hosted service, not a fire-and-forget task, so host shutdown cancels the run and waits for the loop.
    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var run in _queue.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            var operation = run.Operation;
            CancellationToken operationToken;
            lock (_lock)
            {
                operationToken = _operationCts?.Token ?? CancellationToken.None;

            }

            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, operationToken);
            if (run.Rebuild is not null)
            {
                await ExecuteRebuildAsync(run.Rebuild, run.RunId, linkedCts.Token, stoppingToken).ConfigureAwait(false);
                continue;
            }

            HarvestMaintenanceStatus terminal;
            try
            {
                linkedCts.Token.ThrowIfCancellationRequested();
                HarvestMaintenancePreview? preview = null;
                if (operation is not HarvestMaintenanceOperation.Backfill and not HarvestMaintenanceOperation.BackfillSourceHarvestedUtc)
                {
                    try { preview = await _store.GetMaintenancePreviewAsync(linkedCts.Token).ConfigureAwait(false); }
                    catch (OperationCanceledException) when (linkedCts.IsCancellationRequested) { throw; }
                    catch (Exception exception)
                    {
                        _logger.LogWarning(exception, "Harvest.Maintenance.PreviewUnavailable operation={Operation}", operation);
                    }
                }
                linkedCts.Token.ThrowIfCancellationRequested();
                var refusal = HarvestMaintenanceRolloutGate.Evaluate(operation, preview);
                lock (_lock)
                {
                    _status = _status with { PreviewAtStart = preview, PreviewAsOfUtc = preview is null ? null : _utcNow() };
                    if (refusal is not null) _status = _status with { State = HarvestMaintenanceRunState.Refused, RefusalReason = refusal, EndedUtc = _utcNow() };
                    terminal = _status;
                }
                if (refusal is not null)
                {
                    _logger.LogInformation("Harvest.Maintenance.Refused operation={Operation} reason={Reason}", operation, refusal);
                    await PersistAsync(terminal).ConfigureAwait(false);
                    continue;
                }
                lock (_lock) { _status = _status with { State = HarvestMaintenanceRunState.Running }; }
                await PersistAsync().ConfigureAwait(false);
                var lastSaved = GetStatus();
                var work = _store.RunMaintenanceAsync(operation, new InlineProgress(UpdateProgress), StopBeforeBatch, linkedCts.Token);
                var outcome = await TrackProgressAsync(work, lastSaved).ConfigureAwait(false);
                terminal = Complete(outcome.DecksAffected, outcome.StopReason, operationToken, stoppingToken, null);
            }
            catch (OperationCanceledException) when (linkedCts.IsCancellationRequested)
            {
                terminal = Complete(null, null, operationToken, stoppingToken, null);
            }
            catch (Exception exception)
            {
                terminal = Complete(null, null, operationToken, stoppingToken, exception);
            }
            await PersistAsync(terminal).ConfigureAwait(false);
        }
    }

    private static async Task<BoardRoleSummaryBuildRecord> ReadSucceededRebuildAsync(
        IBoardRoleSummaryMaintenance rebuild, Guid runId, CancellationToken cancellationToken)
        => await rebuild.GetSucceededBuildAsync(runId, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"The succeeded board-role summary build for maintenance run {runId} was not found.");

    private async Task ExecuteRebuildAsync(
        BoardRoleSummaryBuildHandle handle, Guid runId, CancellationToken operationToken, CancellationToken stoppingToken)
    {
        BoardRoleSummaryBuildOutcome? outcome = null;
        Exception? failure = null;
        try
        {
            if (operationToken.IsCancellationRequested)
            {
                outcome = await _rebuild!.CancelAsync(handle, runId).ConfigureAwait(false);
            }
            else
            {
                lock (_lock)
                {
                    _status = _status with { State = HarvestMaintenanceRunState.Running, LastProgressUtc = _utcNow() };
                }
                await PersistAsync().ConfigureAwait(false);
                var lastSaved = GetStatus();
                var work = _rebuild!.RunMaintenanceAsync(handle, runId, ReportRebuildProgressAsync, operationToken);
                outcome = await TrackProgressAsync(work, lastSaved).ConfigureAwait(false);
            }
        }
        catch (Exception exception)
        {
            failure = exception;
        }
        finally
        {
            await handle.DisposeAsync().ConfigureAwait(false);
        }

        var record = outcome?.Record;
        bool succeeded;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            succeeded = await _rebuild!.HasSucceededAsync(runId, timeout.Token).ConfigureAwait(false);
            if (succeeded && (record is not { Status: BoardRoleSummaryBuildStatus.Succeeded } || record.MaintenanceRunId != runId))
            {
                record = await ReadSucceededRebuildAsync(_rebuild!, runId, timeout.Token).ConfigureAwait(false);
            }
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Harvest.Maintenance.RebuildOutcomeUnavailable runId={RunId}", runId);
            succeeded = false;
            record = null;
            failure = null;
        }

        if (!succeeded && record is null && failure is null)
        {
            // Keep the durable run pending so startup can reconcile it against the build record.
            lock (_lock)
            {
                _status = _status with { State = HarvestMaintenanceRunState.Interrupted, EndedUtc = _utcNow() };
            }
            return;
        }

        HarvestMaintenanceStatus terminal;
        lock (_lock)
        {
            var state = succeeded ? HarvestMaintenanceRunState.Finished
                : _status.StopRequested && operationToken.IsCancellationRequested ? HarvestMaintenanceRunState.Stopped
                : stoppingToken.IsCancellationRequested ? HarvestMaintenanceRunState.Interrupted
                : HarvestMaintenanceRunState.Failed;
            terminal = _status = _status with
            {
                State = state,
                EndedUtc = record is null ? _utcNow() : new DateTimeOffset(record.EndedUtc),
                SummaryRoleRows = record?.RoleRows,
                SummaryPresenceRows = record?.PresenceRows
            };
        }

        if (terminal.State == HarvestMaintenanceRunState.Failed)
            _logger.LogError(failure, "Harvest.Maintenance.RebuildFailed runId={RunId} reason={Reason}", runId, record?.ErrorText);
        await PersistAsync(terminal).ConfigureAwait(false);
    }

    private Task ReportRebuildProgressAsync(BoardRoleSummaryBuildProgress progress, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            _status = _status with { RebuildProgress = progress, LastProgressUtc = _utcNow() };
        }
        return Task.CompletedTask;
    }

    private async Task<T> TrackProgressAsync<T>(Task<T> work, HarvestMaintenanceStatus lastSaved)
    {
        while (!work.IsCompleted)
        {
            using var tick = new CancellationTokenSource();
            var delay = Task.Delay(_persistInterval, tick.Token);
            if (await Task.WhenAny(work, delay).ConfigureAwait(false) == work)
            {
                tick.Cancel();
                break;
            }
            var current = GetStatus();
            if (current == lastSaved) continue;
            await PersistAsync(current).ConfigureAwait(false);
            lastSaved = current;
        }
        return await work.ConfigureAwait(false);
    }

    private async Task PersistAsync(HarvestMaintenanceStatus? captured = null)
    {
        var status = captured ?? GetStatus();
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await _runStore.SaveAsync(status, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Harvest.Maintenance.PersistFailed operation={Operation} state={State}", status.Operation, status.State);
        }
    }

    private sealed class InlineProgress(Action<DeckPruningProgress> report) : IProgress<DeckPruningProgress>
    {
        public void Report(DeckPruningProgress value) => report(value);
    }

    /// <inheritdoc/>
    public override void Dispose()
    {
        lock (_lock)
        {
            _operationCts?.Dispose();
        }

        base.Dispose();
    }

    private HarvestMaintenanceStatus Complete(int? decksAffected, DeckPruningStopReason? stopReason, CancellationToken operationToken, CancellationToken stoppingToken, Exception? exception)
    {
        HarvestMaintenanceStatus status;
        lock (_lock)
        {
            var state = operationToken.IsCancellationRequested && _status.StopRequested ? HarvestMaintenanceRunState.Stopped
                : stoppingToken.IsCancellationRequested && !_status.StopRequested ? HarvestMaintenanceRunState.Interrupted
                : exception is not null ? HarvestMaintenanceRunState.Failed : HarvestMaintenanceRunState.Finished;
            status = _status = _status with { State = state, EndedUtc = _utcNow(), DecksAffected = decksAffected ?? _status.DecksAffected, StopReason = stopReason };
        }

        switch (status.State)
        {
            case HarvestMaintenanceRunState.Stopped:
                _logger.LogInformation("Harvest.Maintenance.Stopped operation={Operation} decksAffected={DecksAffected}", status.Operation, status.DecksAffected);
                break;
            case HarvestMaintenanceRunState.Interrupted:
                // Why: shutdown is Interrupted; only an operator Stop is Stopped.
                _logger.LogWarning("Harvest.Maintenance.Interrupted operation={Operation} decksAffected={DecksAffected}", status.Operation, status.DecksAffected);
                break;
            case HarvestMaintenanceRunState.Failed:
                _logger.LogError(exception, "Harvest.Maintenance.Failed operation={Operation}", status.Operation);
                break;
            default:
                _logger.LogInformation("Harvest.Maintenance.Finished operation={Operation} decksAffected={DecksAffected} stopReason={StopReason}", status.Operation, status.DecksAffected, stopReason);
                break;
        }
        return status;
    }

    private void UpdateProgress(DeckPruningProgress progress)
    {
        CancellationTokenSource? cancellation;
        lock (_lock)
        {
            _batchInFlight = false;
            cancellation = _status.StopRequested ? _operationCts : null;
            if (_status.IsRunning && progress.DecksAffected >= _status.DecksAffected && progress.Batches >= _status.Batches
                && (progress.DecksAffected != _status.DecksAffected || progress.Batches != _status.Batches))
            {
                _status = _status with { DecksAffected = progress.DecksAffected, Batches = progress.Batches, LastProgressUtc = _utcNow() };
            }
        }
        // Why: the reported batch has committed; cancellation must run outside the status lock.
        cancellation?.Cancel();
    }
}
