using Microsoft.Extensions.Options;

namespace DeckFlow.Web.Services.Harvest;

/// <summary>Starts a rebuild for the current UTC slot when it has no successful build.</summary>
public sealed class BoardRoleSummaryScheduleService : BackgroundService
{
    private readonly BoardRoleSummaryScheduleOptions _options;
    private readonly IBoardRoleSummaryScheduleStore _scheduleStore;
    private readonly IBoardRoleSummaryMaintenance _rebuild;
    private readonly Func<DateTime, CancellationToken, Task<HarvestMaintenanceStartResult>> _tryStartNightlyAsync;
    private readonly Func<HarvestMaintenanceStatus> _getStatus;
    private readonly ILogger<BoardRoleSummaryScheduleService> _logger;
    private readonly TimeProvider _timeProvider;
    private DateTime _retrySlotUtc;
    private DateTime _retryAfterUtc;
    private DateTime? _runningSlotUtc;

    /// <summary>Creates a scheduler that admits nightly rebuilds through the maintenance runner.</summary>
    /// <param name="options">Defines the delay before retrying a failed rebuild.</param>
    /// <param name="scheduleStore">Reads the current operator schedule each tick.</param>
    /// <param name="rebuild">Reads successful builds to determine whether the slot is due.</param>
    /// <param name="runner">Reserves due rebuilds through shared maintenance admission.</param>
    /// <param name="logger">Records errors during scheduled checks.</param>
    /// <param name="timeProvider">Supplies UTC time for slot, retry, and timer calculations.</param>
    public BoardRoleSummaryScheduleService(
        IOptions<BoardRoleSummaryScheduleOptions> options,
        IBoardRoleSummaryScheduleStore scheduleStore,
        IBoardRoleSummaryMaintenance rebuild,
        HarvestMaintenanceRunner runner,
        ILogger<BoardRoleSummaryScheduleService> logger,
        TimeProvider? timeProvider = null)
        : this(options, scheduleStore, rebuild, runner.TryStartNightlyAsync, runner.GetStatus, logger, timeProvider ?? TimeProvider.System)
    {
    }

    internal BoardRoleSummaryScheduleService(
        IOptions<BoardRoleSummaryScheduleOptions> options,
        IBoardRoleSummaryScheduleStore scheduleStore,
        IBoardRoleSummaryMaintenance rebuild,
        Func<DateTime, CancellationToken, Task<HarvestMaintenanceStartResult>> tryStartNightlyAsync,
        Func<HarvestMaintenanceStatus> getStatus,
        ILogger<BoardRoleSummaryScheduleService> logger,
        TimeProvider timeProvider)
    {
        _options = options.Value;
        _scheduleStore = scheduleStore;
        _rebuild = rebuild;
        _tryStartNightlyAsync = tryStartNightlyAsync;
        _getStatus = getStatus;
        _logger = logger;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_rebuild.IsSupported) return;

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1), _timeProvider);
        do
        {
            try
            {
                await TickAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                _logger.LogWarning(exception, "Harvest.Maintenance.NightlyRebuildTickFailed");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }

    internal async Task TickAsync(CancellationToken cancellationToken)
    {
        if (!_rebuild.IsSupported) return;

        var schedule = await _scheduleStore.GetAsync(cancellationToken).ConfigureAwait(false);
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        if (schedule.GetSlots(now).DueSlotUtc is not { } slot) return;
        if (_retrySlotUtc == slot && now < _retryAfterUtc) return;

        if (await _rebuild.GetLatestSucceededEndUtcAsync(cancellationToken).ConfigureAwait(false) >= slot)
        {
            _runningSlotUtc = null;
            return;
        }

        if (_runningSlotUtc is { } runningSlot)
        {
            if (_getStatus().IsRebuildRunning) return;
            _runningSlotUtc = null;
            if (runningSlot == slot)
            {
                DelayRetry(runningSlot);
                return;
            }
        }

        var result = await _tryStartNightlyAsync(slot, cancellationToken).ConfigureAwait(false);
        if (result == HarvestMaintenanceStartResult.Started)
        {
            _runningSlotUtc = slot;
        }
        else if (result != HarvestMaintenanceStartResult.NotDue)
        {
            DelayRetry(slot);
            _logger.LogInformation("Harvest.Maintenance.NightlyRebuildDeferred slotUtc={SlotUtc} reason={Reason}", slot, result.RefusalReason);
        }
    }

    private void DelayRetry(DateTime slotUtc)
    {
        _retrySlotUtc = slotUtc;
        _retryAfterUtc = _timeProvider.GetUtcNow().UtcDateTime.AddMinutes(_options.RetryDelayMinutes);
    }
}
