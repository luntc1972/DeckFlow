using Microsoft.Extensions.Options;

namespace DeckFlow.Web.Services.Harvest;

/// <summary>Starts a rebuild for the current UTC slot when it has no successful build.</summary>
/// <param name="options">Defines the nightly rebuild slot and retry delay.</param>
/// <param name="rebuild">Reads successful builds to determine whether the slot is due.</param>
/// <param name="runner">Reserves due rebuilds through shared maintenance admission.</param>
/// <param name="logger">Records errors during scheduled checks.</param>
/// <param name="timeProvider">Supplies UTC time for slot, retry, and timer calculations.</param>
public sealed class BoardRoleSummaryScheduleService(
    IOptions<BoardRoleSummaryScheduleOptions> options,
    IBoardRoleSummaryMaintenance rebuild,
    HarvestMaintenanceRunner runner,
    ILogger<BoardRoleSummaryScheduleService> logger,
    TimeProvider? timeProvider = null) : BackgroundService
{
    private readonly BoardRoleSummaryScheduleOptions _options = options.Value;
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private DateTime _retrySlotUtc;
    private DateTime _retryAfterUtc;
    private bool _waitingForRun;

    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled || !rebuild.IsSupported) return;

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
                logger.LogWarning(exception, "Harvest.Maintenance.NightlyRebuildTickFailed");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }

    internal async Task TickAsync(CancellationToken cancellationToken)
    {
        if (!_options.Enabled || !rebuild.IsSupported) return;

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var slot = now.Date.AddHours(_options.UtcHour);
        if (now < slot) slot = slot.AddDays(-1);
        if (_retrySlotUtc == slot && now < _retryAfterUtc) return;

        if (await rebuild.GetLatestSucceededEndUtcAsync(cancellationToken).ConfigureAwait(false) >= slot)
        {
            _waitingForRun = false;
            return;
        }

        if (_waitingForRun)
        {
            if (runner.GetStatus().IsRebuildRunning) return;
            _waitingForRun = false;
            DelayRetry(slot);
            return;
        }

        var result = await runner.TryStartNightlyAsync(slot, cancellationToken).ConfigureAwait(false);
        if (result == HarvestMaintenanceStartResult.Started)
        {
            _waitingForRun = true;
        }
        else if (result != HarvestMaintenanceStartResult.NotDue)
        {
            DelayRetry(slot);
            logger.LogInformation("Harvest.Maintenance.NightlyRebuildDeferred slotUtc={SlotUtc} reason={Reason}", slot, result.RefusalReason);
        }
    }

    private void DelayRetry(DateTime slotUtc)
    {
        _retrySlotUtc = slotUtc;
        _retryAfterUtc = _timeProvider.GetUtcNow().UtcDateTime.AddMinutes(_options.RetryDelayMinutes);
    }
}
