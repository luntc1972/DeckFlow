using System.Data.Common;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Models;
using DeckFlow.Core.Reporting;
using DeckFlow.Web.Models.Admin;
using DeckFlow.Web.Security;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.Harvest;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;

namespace DeckFlow.Web.Controllers.Admin;

/// <summary>
/// Operator UI for /Admin/Harvest. Renders the harvest control page and handles
/// run, cancel, URL import, and schedule write actions behind the existing admin gate.
/// </summary>
[Route("Admin/Harvest")]
public sealed class AdminHarvestController : Controller
{
    private const string OpenPanelKey = "AdminHarvestOpenPanel";
    private const string BannerKey = "AdminHarvestBanner";
    private const string BannerToneKey = "AdminHarvestBannerTone";
    private const int RebuildHistoryWindowSize = 10;
    private const string StatusCacheKey = "admin.harvest.status.v1";
    internal const int MaxCommanderExportRows = 25000;

    private readonly IArchidektCacheJobService _jobService;
    private readonly IHarvestRunStore _runStore;
    private readonly IHarvestScheduleStore _scheduleStore;
    private readonly IHarvestScheduleCache _scheduleCache;
    private readonly IHarvestUpdateScheduleStore _updateScheduleStore;
    private readonly IHarvestUpdateScheduleCache _updateScheduleCache;
    private readonly IHarvestThrottleStore _throttleStore;
    private readonly IHarvestStatsAggregator _statsAggregator;
    private readonly IArchidektDeckImporter _deckImporter;
    private readonly ICategoryKnowledgeStore _categoryStore;
    private readonly ICommanderCategoryService _commanderCategoryService;
    private readonly IHarvestMaintenanceRunner _maintenanceRunner;
    private readonly HarvestAdmissionLock _admission;
    private readonly IBoardRoleSummaryMaintenance? _boardRoleSummary;
    private readonly IBoardRoleSummaryScheduleStore _boardRoleScheduleStore;
    private readonly IMemoryCache _memoryCache;
    private readonly ILogger<AdminHarvestController> _logger;

    /// <summary>
    /// Creates the admin harvest controller.
    /// </summary>
    public AdminHarvestController(
        IArchidektCacheJobService jobService,
        IHarvestRunStore runStore,
        IHarvestScheduleStore scheduleStore,
        IHarvestScheduleCache scheduleCache,
        IHarvestUpdateScheduleStore updateScheduleStore,
        IHarvestUpdateScheduleCache updateScheduleCache,
        IBoardRoleSummaryScheduleStore boardRoleScheduleStore,
        IHarvestThrottleStore throttleStore,
        IHarvestStatsAggregator statsAggregator,
        IArchidektDeckImporter deckImporter,
        ICategoryKnowledgeStore categoryStore,
        ICommanderCategoryService commanderCategoryService,
        IHarvestMaintenanceRunner maintenanceRunner,
        IMemoryCache memoryCache,
        ILogger<AdminHarvestController> logger,
        HarvestAdmissionLock? admission = null,
        IBoardRoleSummaryMaintenance? boardRoleSummary = null)
    {
        ArgumentNullException.ThrowIfNull(jobService);
        ArgumentNullException.ThrowIfNull(runStore);
        ArgumentNullException.ThrowIfNull(scheduleStore);
        ArgumentNullException.ThrowIfNull(scheduleCache);
        ArgumentNullException.ThrowIfNull(updateScheduleStore);
        ArgumentNullException.ThrowIfNull(updateScheduleCache);
        ArgumentNullException.ThrowIfNull(boardRoleScheduleStore);
        ArgumentNullException.ThrowIfNull(throttleStore);
        ArgumentNullException.ThrowIfNull(statsAggregator);
        ArgumentNullException.ThrowIfNull(deckImporter);
        ArgumentNullException.ThrowIfNull(categoryStore);
        ArgumentNullException.ThrowIfNull(commanderCategoryService);
        ArgumentNullException.ThrowIfNull(maintenanceRunner);
        ArgumentNullException.ThrowIfNull(memoryCache);
        ArgumentNullException.ThrowIfNull(logger);

        _jobService = jobService;
        _runStore = runStore;
        _scheduleStore = scheduleStore;
        _scheduleCache = scheduleCache;
        _updateScheduleStore = updateScheduleStore;
        _updateScheduleCache = updateScheduleCache;
        _throttleStore = throttleStore;
        _statsAggregator = statsAggregator;
        _deckImporter = deckImporter;
        _categoryStore = categoryStore;
        _commanderCategoryService = commanderCategoryService;
        _maintenanceRunner = maintenanceRunner;
        _admission = admission ?? new HarvestAdmissionLock();
        _boardRoleSummary = boardRoleSummary;
        _boardRoleScheduleStore = boardRoleScheduleStore;
        _memoryCache = memoryCache;
        _logger = logger;
    }

    /// <summary>
    /// Renders harvest status, recent runs, schedule state, and aggregate stats.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token for admin data reads.</param>
    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken = default)
    {
        var activeRunTask = _runStore.GetActiveAsync(cancellationToken);
        var recentRunsTask = _runStore.GetRecentAsync(10, cancellationToken);
        var throttleTask = _throttleStore.GetAsync(cancellationToken);
        await Task.WhenAll(activeRunTask, recentRunsTask, throttleTask).ConfigureAwait(false);
        var activeRun = await activeRunTask.ConfigureAwait(false);
        var recentRuns = await recentRunsTask.ConfigureAwait(false);
        var throttle = await throttleTask.ConfigureAwait(false);
        HarvestStatsPayload? stats = null;

        try
        {
            stats = await _statsAggregator.GetAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Harvest stats aggregation failed for /Admin/Harvest.");
        }

        var supportsRebuild = _boardRoleSummary?.IsSupported == true;
        IReadOnlyList<BoardRoleSummaryBuildRecord> builds = [];
        BoardRoleSummaryScheduleSnapshot? boardRoleSchedule = null;
        DateTime? lastSuccessfulRebuildUtc = null;
        BoardRoleSummaryBuildRecord? lastFailedRebuild = null;
        if (supportsRebuild)
        {
            (builds, lastSuccessfulRebuildUtc, lastFailedRebuild) = await LoadRebuildHistoryAsync(cancellationToken).ConfigureAwait(false);

            try
            {
                boardRoleSchedule = await _boardRoleScheduleStore.GetAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                _logger.LogWarning(exception, "Harvest.Maintenance.RebuildScheduleUnavailable");
            }
        }

        var viewModel = new AdminHarvestViewModel
        {
            ActiveRun = activeRun,
            RecentRuns = recentRuns,
            Schedule = _scheduleCache.Snapshot(),
            UpdateSchedule = _updateScheduleCache.Snapshot(),
            RatePerMinute = throttle.MaxRequestsPerMinute,
            RateLimitedUtc = throttle.RateLimitedUtc,
            OpenPanel = TempData[OpenPanelKey] as string,
            LastBanner = TempData[BannerKey] as string,
            LastBannerIsInfo = string.Equals(TempData[BannerToneKey] as string, "info", StringComparison.Ordinal),
            LastBannerIsError = string.Equals(TempData[BannerToneKey] as string, "danger", StringComparison.Ordinal),
            Stats = stats,
            Maintenance = await _maintenanceRunner.GetStatusAsync(cancellationToken).ConfigureAwait(false),
            MaintenanceAsOfUtc = DateTimeOffset.UtcNow,
            SupportsBoardRoleSummaryRebuild = supportsRebuild,
            RecentBoardRoleSummaryBuilds = builds,
            BoardRoleSummarySchedule = boardRoleSchedule,
            LastSuccessfulBoardRoleSummaryRebuildUtc = lastSuccessfulRebuildUtc,
            LastFailedBoardRoleSummaryRebuild = lastFailedRebuild,
        };

        return View(viewModel);
    }

    private async Task<(IReadOnlyList<BoardRoleSummaryBuildRecord> Builds, DateTime? LastSuccessfulRebuildUtc,
        BoardRoleSummaryBuildRecord? LastFailedRebuild)> LoadRebuildHistoryAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<BoardRoleSummaryBuildRecord> builds = [];
        DateTime? lastSuccessfulRebuildUtc = null;
        BoardRoleSummaryBuildRecord? olderNonRejectedBuild = null;
        try
        {
            builds = await _boardRoleSummary!.GetRecentBuildsAsync(RebuildHistoryWindowSize, cancellationToken).ConfigureAwait(false);
            lastSuccessfulRebuildUtc = builds.FirstOrDefault(build => build.Status == BoardRoleSummaryBuildStatus.Succeeded)?.EndedUtc;
            if (lastSuccessfulRebuildUtc is null && builds.Count == RebuildHistoryWindowSize)
            {
                lastSuccessfulRebuildUtc = await _boardRoleSummary!.GetLatestSucceededEndUtcAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(exception, "Harvest.Maintenance.RebuildHistoryUnavailable");
        }

        if (builds.Count == RebuildHistoryWindowSize && builds.All(build => build.Status == BoardRoleSummaryBuildStatus.Rejected))
        {
            try
            {
                olderNonRejectedBuild = await _boardRoleSummary!.GetLatestNonRejectedBuildAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                _logger.LogWarning(exception, "Harvest.Maintenance.RebuildHistoryUnavailable");
            }
        }

        var latestRebuild = builds.FirstOrDefault(build => build.Status != BoardRoleSummaryBuildStatus.Rejected)
            ?? olderNonRejectedBuild;
        return (builds, lastSuccessfulRebuildUtc,
            latestRebuild is { Status: BoardRoleSummaryBuildStatus.Failed } ? latestRebuild : null);
    }

    /// <summary>Starts the retention drain after the purge step has completed.</summary>
    [HttpPost("maintenance/drain")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MaintenanceDrain(bool confirmed)
    {
        var sameOriginFailure = ValidateSameOriginRequest();
        if (sameOriginFailure is not null) return sameOriginFailure;
        RecordPanel(AdminHarvestViewModel.MaintenancePanel);
        if (!confirmed) return RefuseMaintenance(HarvestMaintenanceOperation.Drain, "not_confirmed", "Tick the confirmation box to start Retention drain.");
        return await StartMaintenance(HarvestMaintenanceOperation.Drain).ConfigureAwait(false);
    }

    /// <summary>Starts the purge operation.</summary>
    [HttpPost("maintenance/purge")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MaintenancePurge(bool confirmed)
    {
        var sameOriginFailure = ValidateSameOriginRequest();
        if (sameOriginFailure is not null) return sameOriginFailure;
        RecordPanel(AdminHarvestViewModel.MaintenancePanel);
        return confirmed
            ? await StartMaintenance(HarvestMaintenanceOperation.Purge).ConfigureAwait(false)
            : RefuseMaintenance(HarvestMaintenanceOperation.Purge, "not_confirmed", "Tick the confirmation box to start Purge.");
    }

    /// <summary>Starts metadata refetch after purge and retention drain complete.</summary>
    [HttpPost("maintenance/refetch")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MaintenanceRefetch(bool confirmed)
    {
        var sameOriginFailure = ValidateSameOriginRequest();
        if (sameOriginFailure is not null) return sameOriginFailure;
        RecordPanel(AdminHarvestViewModel.MaintenancePanel);
        if (!confirmed) return RefuseMaintenance(HarvestMaintenanceOperation.Refetch, "not_confirmed", "Tick the confirmation box to start Refetch.");
        return await StartMaintenance(HarvestMaintenanceOperation.Refetch).ConfigureAwait(false);
    }

    /// <summary>Starts or resumes the stored-live-row marker backfill.</summary>
    [HttpPost("maintenance/backfill")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MaintenanceBackfill(bool confirmed)
    {
        var sameOriginFailure = ValidateSameOriginRequest();
        if (sameOriginFailure is not null) return sameOriginFailure;
        RecordPanel(AdminHarvestViewModel.MaintenancePanel);
        return confirmed
            ? await StartMaintenance(HarvestMaintenanceOperation.Backfill).ConfigureAwait(false)
            : RefuseMaintenance(HarvestMaintenanceOperation.Backfill, "not_confirmed", "Tick the confirmation box to start Marker backfill.");
    }

    /// <summary>Starts the source harvest timestamp backfill.</summary>
    [HttpPost("maintenance/backfill-source-harvested-utc")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MaintenanceBackfillSourceHarvestedUtc(bool confirmed)
    {
        var sameOriginFailure = ValidateSameOriginRequest();
        if (sameOriginFailure is not null) return sameOriginFailure;
        RecordPanel(AdminHarvestViewModel.MaintenancePanel);

        const HarvestMaintenanceOperation operation = HarvestMaintenanceOperation.BackfillSourceHarvestedUtc;
        return confirmed
            ? await StartMaintenance(operation).ConfigureAwait(false)
            : RefuseMaintenance(operation, "not_confirmed", "Tick the confirmation box to start Source timestamp backfill.");
    }

    /// <summary>Starts a PostgreSQL board-role summary rebuild.</summary>
    [HttpPost("maintenance/rebuild-board-role-summary")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MaintenanceRebuildBoardRoleSummary(bool confirmed)
    {
        var sameOriginFailure = ValidateSameOriginRequest();
        if (sameOriginFailure is not null) return sameOriginFailure;
        RecordPanel(AdminHarvestViewModel.MaintenancePanel);

        const HarvestMaintenanceOperation operation = HarvestMaintenanceOperation.RebuildBoardRoleSummary;
        if (_boardRoleSummary?.IsSupported != true)
        {
            return BoardRoleSummaryRequiresPostgres();
        }

        return confirmed
            ? await StartMaintenance(operation).ConfigureAwait(false)
            : RefuseMaintenance(operation, "not_confirmed", "Tick the confirmation box to start the board-role summary rebuild.");
    }

    /// <summary>Saves the nightly rebuild schedule for PostgreSQL.</summary>
    [HttpPost("maintenance/board-role-summary-schedule")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveBoardRoleSummarySchedule(bool enabled, int? utcHour, CancellationToken cancellationToken)
    {
        var sameOriginFailure = ValidateSameOriginRequest();
        if (sameOriginFailure is not null) return sameOriginFailure;
        RecordPanel(AdminHarvestViewModel.BoardRolePanel);
        if (_boardRoleSummary?.IsSupported != true)
        {
            return BoardRoleSummaryRequiresPostgres();
        }
        if (!ModelState.IsValid || utcHour is not (>= 0 and <= 23))
        {
            SetBanner("Invalid board-role rebuild hour. Choose an hour from 00:00 to 23:00 UTC.", isError: true);
            return RedirectToAction(nameof(Index));
        }

        await _boardRoleScheduleStore.SaveAsync(enabled, utcHour.Value, DateTimeOffset.UtcNow, cancellationToken).ConfigureAwait(false);
        SetBanner("Board-role rebuild schedule updated.");
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Requests that the active maintenance operation stop.</summary>
    [HttpPost("maintenance/stop")]
    [ValidateAntiForgeryToken]
    public IActionResult MaintenanceStop()
    {
        var sameOriginFailure = ValidateSameOriginRequest();
        if (sameOriginFailure is not null) return sameOriginFailure;
        RecordPanel(AdminHarvestViewModel.MaintenancePanel);
        var operation = _maintenanceRunner.GetStatus().Operation;
        var requested = _maintenanceRunner.RequestStop();
        if (requested)
        {
            SetBanner(HarvestMaintenanceStatusText.StopRequestedMessage(operation), tone: "info");
        }
        else SetBanner("Nothing to stop.", isError: true);
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Shows current maintenance work counts.</summary>
    [HttpPost("maintenance/preview")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MaintenancePreview(CancellationToken cancellationToken)
    {
        var sameOriginFailure = ValidateSameOriginRequest();
        if (sameOriginFailure is not null) return sameOriginFailure;
        RecordPanel(AdminHarvestViewModel.MaintenancePanel);
        var stopwatch = Stopwatch.StartNew();
        var (preview, timedOut) = await ReadMaintenancePreviewAsync(cancellationToken).ConfigureAwait(false);
        stopwatch.Stop();
        var asOf = DateTimeOffset.UtcNow.ToString("HH:mm:ss 'UTC'", CultureInfo.InvariantCulture);
        var message = timedOut
            ? $"Preview timed out after {((long)stopwatch.Elapsed.TotalSeconds).ToString(CultureInfo.InvariantCulture)} s."
            : preview is null ? "Maintenance counts are unavailable."
            : preview.MarkerBackfillPending ? "Maintenance counts wait for the marker backfill. Run Marker backfill first."
            : $"Retention excess: {preview.RetentionExcessDecks}; purge candidates: {preview.PurgeCandidates}; refetch candidates: {preview.RefetchCandidates}; queued for refetch: {preview.QueuedForRefetch} (counts as of {asOf}).";
        SetBanner(message, preview is null || preview.MarkerBackfillPending);
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Describes the latest maintenance run for the operator card.</summary>
    [HttpGet("maintenance/status")]
    public async Task<IActionResult> MaintenanceStatus(CancellationToken cancellationToken)
    {
        var sameOriginFailure = ValidateSameOriginRequest();
        if (sameOriginFailure is not null) return sameOriginFailure;
        var status = await _maintenanceRunner.GetStatusAsync(cancellationToken).ConfigureAwait(false);
        Response.Headers.CacheControl = "no-store";
        return Json(HarvestMaintenanceStatusText.Describe(status, DateTimeOffset.UtcNow));
    }

    private async Task<(HarvestMaintenancePreview? Preview, bool TimedOut)> ReadMaintenancePreviewAsync(CancellationToken cancellationToken)
    {
        try
        {
            return (await _categoryStore.GetMaintenancePreviewAsync(cancellationToken).ConfigureAwait(false), false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Harvest.Maintenance.PreviewUnavailable");
            for (Exception? current = exception; current is not null; current = current.InnerException)
            {
                if (current is TimeoutException || current is DbException { SqlState: "57014" }) return (null, true);
            }
            return (null, false);
        }
    }

    private async Task<IActionResult> StartMaintenance(HarvestMaintenanceOperation operation)
    {
        var label = HarvestMaintenanceStatusText.Label(operation);
        var result = await _maintenanceRunner.TryStartAsync(operation).ConfigureAwait(false);
        if (result == HarvestMaintenanceStartResult.NotRecorded)
        {
            SetBanner($"{label} was not started: its run record could not be saved. Nothing was changed; see the logs.", isError: true);
            return RedirectToAction(nameof(Index));
        }
        if (result.RefusalReason is { } refusal)
        {
            SetBanner(refusal, isError: true);
            return RedirectToAction(nameof(Index));
        }
        var started = result == HarvestMaintenanceStartResult.Started;
        _logger.LogInformation("Harvest.Maintenance.Requested operation={Operation} result={Result}", operation, result);
        if (started) SetBanner($"{label} started. The Harvest maintenance card shows its progress.");
        else
        {
            SetBanner(HarvestMaintenanceStatusText.AlreadyActive(_maintenanceRunner.GetStatus()), tone: "info");
        }
        return RedirectToAction(nameof(Index));
    }

    private IActionResult RefuseHarvestDuringRebuild()
    {
        SetBanner("A board-role summary rebuild is active. No harvest run was queued.", isError: true);
        return RedirectToAction(nameof(Index));
    }

    private IActionResult BoardRoleSummaryRequiresPostgres()
    {
        SetBanner("Board-role summary rebuild requires PostgreSQL.", isError: true);
        return RedirectToAction(nameof(Index));
    }

    private IActionResult RefuseMaintenance(HarvestMaintenanceOperation operation, string reason, string message)
    {
        _logger.LogWarning("Harvest.Maintenance.Refused operation={Operation} reason={Reason}", operation, reason);
        SetBanner(message, isError: true);
        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// Returns the harvested-commanders partial grid for the requested page.
    /// </summary>
    /// <param name="page">One-based processed-commander page to render.</param>
    /// <param name="search">Optional commander-name prefix.</param>
    /// <param name="sortBy">Optional sort-column token.</param>
    /// <param name="sortDir">Optional sort-direction token.</param>
    /// <param name="cancellationToken">Cancellation token for admin data reads.</param>
    [HttpGet("commanders")]
    public async Task<IActionResult> Commanders(int page = 1, string? search = null, string? sortBy = null, string? sortDir = null, CancellationToken cancellationToken = default)
    {
        var sameOriginFailure = ValidateSameOriginRequest();
        if (sameOriginFailure is not null)
        {
            return sameOriginFailure;
        }

        var query = CommanderGridQuery.FromRequest(search, sortBy, sortDir);
        page = Math.Max(page, 1);
        const int pageSize = AdminHarvestViewModel.DefaultDeckPageSize;
        var deckTotal = await _categoryStore.GetFilteredProcessedCommanderCountAsync(query, cancellationToken).ConfigureAwait(false);
        var deckTotalPages = (int)Math.Ceiling((double)Math.Max(deckTotal, 1) / Math.Max(pageSize, 1));
        page = Math.Min(page, deckTotalPages);
        var pagedCommanders = await _categoryStore.GetFilteredProcessedCommandersAsync(page, pageSize, query, cancellationToken).ConfigureAwait(false);

        var model = new CommandersGridViewModel
        {
            HarvestedCommanders = pagedCommanders,
            DeckPage = page,
            DeckPageSize = pageSize,
            DeckTotalCount = deckTotal,
            Query = query,
        };

        return PartialView("_CommandersGrid", model);
    }

    /// <summary>
    /// Downloads the current filtered and sorted harvested-commanders view as CSV.
    /// </summary>
    /// <param name="search">Optional commander-name prefix.</param>
    /// <param name="sortBy">Optional sort-column token.</param>
    /// <param name="sortDir">Optional sort-direction token.</param>
    /// <param name="cancellationToken">Cancellation token for admin data reads.</param>
    [HttpPost("commanders/export")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ExportCommanders(string? search = null, string? sortBy = null, string? sortDir = null, CancellationToken cancellationToken = default)
    {
        var sameOriginFailure = ValidateSameOriginRequest();
        if (sameOriginFailure is not null)
        {
            return sameOriginFailure;
        }

        var query = CommanderGridQuery.FromRequest(search, sortBy, sortDir);
        var commanders = await _categoryStore.GetAllFilteredProcessedCommandersAsync(query, MaxCommanderExportRows + 1, cancellationToken);
        var truncated = commanders.Count > MaxCommanderExportRows;
        var csv = CommandersListExport.BuildCsv(truncated ? commanders.Take(MaxCommanderExportRows) : commanders);
        // Why: Excel otherwise reads accented commander names as the local system codepage.
        var preamble = Encoding.UTF8.GetPreamble();
        var bytes = new byte[preamble.Length + Encoding.UTF8.GetByteCount(csv)];
        preamble.CopyTo(bytes, 0);
        Encoding.UTF8.GetBytes(csv, 0, csv.Length, bytes, preamble.Length);
        var marker = truncated ? $"-truncated-first-{MaxCommanderExportRows}" : string.Empty;
        var fileName = $"harvested-commanders-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}{marker}.csv";
        return File(bytes, "text/csv; charset=utf-8", fileName);
    }

    /// <summary>
    /// Renders category summaries for a harvested commander.
    /// </summary>
    /// <param name="name">Commander name supplied in the query string.</param>
    /// <param name="cancellationToken">Cancellation token for the category lookup.</param>
    [HttpGet("commander-categories")]
    public async Task<IActionResult> CommanderCategories([FromQuery] string? name, CancellationToken cancellationToken = default)
    {
        var sameOriginFailure = ValidateSameOriginRequest();
        if (sameOriginFailure is not null)
        {
            return sameOriginFailure;
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            return BadRequest();
        }

        var result = await _commanderCategoryService.LookupAsync(name, cancellationToken, includeProcessedDeckCount: false).ConfigureAwait(false);
        var model = new CommanderCategoryBreakdownViewModel
        {
            CommanderName = result.CommanderName,
            Summaries = result.Summaries,
            CommanderDeckCount = result.CardDeckTotals.TotalDeckCount,
        };

        return PartialView("_CommanderCategoryBreakdown", model);
    }

    /// <summary>
    /// Returns the cached harvest status payload used by the admin page polling loop.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token for status reads.</param>
    [HttpGet("status")]
    public async Task<IActionResult> Status(CancellationToken cancellationToken)
    {
        var sameOriginFailure = ValidateSameOriginRequest();
        if (sameOriginFailure is not null)
        {
            return sameOriginFailure;
        }

        var payload = await _memoryCache.GetOrCreateAsync(StatusCacheKey, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(1);

            var active = await _runStore.GetActiveAsync(cancellationToken).ConfigureAwait(false);
            var recentRunsRevision = await _runStore.GetRecentRevisionAsync(cancellationToken).ConfigureAwait(false);
            return new HarvestStatusPayload(
                State: active?.State.ToString() ?? "Idle",
                JobId: active?.Id,
                Kind: active?.Kind.ToString(),
                DecksProcessed: active?.DecksProcessed ?? 0,
                StartedUtc: active?.StartedUtc,
                CompletedUtc: active?.CompletedUtc,
                ErrorMessage: active?.ErrorMessage,
                RecentRunsRevision: recentRunsRevision);
        }).ConfigureAwait(false);

        return Json(payload);
    }

    /// <summary>
    /// Queues a bounded Archidekt cache harvest run from the admin controls.
    /// </summary>
    /// <param name="kind">Server-allow-listed posted kind token.</param>
    /// <param name="durationSeconds">Allowed run duration in seconds.</param>
    /// <param name="cancellationToken">Cancellation token for the enqueue request.</param>
    [HttpPost("run")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RunNow(string? kind, int durationSeconds, CancellationToken cancellationToken)
    {
        var sameOriginFailure = ValidateSameOriginRequest();
        if (sameOriginFailure is not null)
        {
            return sameOriginFailure;
        }

        var selectedKind = AdminHarvestViewModel.AllowedRunKinds.FirstOrDefault(allowedKind => string.Equals(AdminHarvestViewModel.RunKindToken(allowedKind), kind, StringComparison.Ordinal));
        if (!string.Equals(AdminHarvestViewModel.RunKindToken(selectedKind), kind, StringComparison.Ordinal))
        {
            SetBanner("Invalid run kind.", isError: true);
            return RedirectToAction(nameof(Index));
        }

        var duration = TimeSpan.Zero;
        if (selectedKind == HarvestRunKind.Bulk)
        {
            if (!AdminHarvestViewModel.AllowedDurationSeconds.Contains(durationSeconds))
            {
                SetBanner("Invalid duration.", isError: true);
                return RedirectToAction(nameof(Index));
            }

            duration = TimeSpan.FromSeconds(durationSeconds);
        }

        using var admission = await _admission.EnterAsync(cancellationToken).ConfigureAwait(false);
        if (_maintenanceRunner.GetStatus().IsRebuildRunning) return RefuseHarvestDuringRebuild();

        var result = await _jobService.EnqueueAsync(selectedKind, duration, HarvestTriggerSource.Manual, cancellationToken).ConfigureAwait(false);
        if (!result.StartedNewJob)
        {
            SetBanner("A harvest run is already active. No new run was queued.", isError: true);
            return RedirectToAction(nameof(Index));
        }

        var banner = selectedKind == HarvestRunKind.Update
            ? $"Update run queued (cap {AdminHarvestViewModel.UpdateRunCapMinutes} min)."
            : $"Run queued (cap {durationSeconds / 60} min).";
        SetBanner(banner);
        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// Requests cancellation of the active harvest run when it matches the supplied job identifier.
    /// </summary>
    /// <param name="jobId">Identifier of the active harvest job to cancel.</param>
    /// <param name="cancellationToken">Cancellation token for the cancel request.</param>
    [HttpPost("cancel/{jobId:guid}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Cancel(Guid jobId, CancellationToken cancellationToken)
    {
        var sameOriginFailure = ValidateSameOriginRequest();
        if (sameOriginFailure is not null) return sameOriginFailure;
        var active = await _runStore.GetActiveAsync(cancellationToken).ConfigureAwait(false);
        if (active is null
            || active.Id != jobId
            || (active.State is not HarvestRunState.Running && active.State is not HarvestRunState.Queued))
        {
            SetBanner("No matching active run to cancel.", isError: true);
            return RedirectToAction(nameof(Index));
        }

        await _runStore.UpdateStateAsync(
            active.Id,
            HarvestRunState.Stopping,
            startedUtc: null,
            completedUtc: null,
            decksProcessed: active.DecksProcessed,
            additionalDecksFound: active.AdditionalDecksFound,
            errorMessage: null,
            cancellationToken).ConfigureAwait(false);

        await _jobService.CancelActiveAsync(cancellationToken).ConfigureAwait(false);
        SetBanner("Cancel requested. Job will stop after current deck.");
        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// Imports one Archidekt deck URL immediately and records the observed category data.
    /// </summary>
    /// <param name="url">Archidekt deck URL to harvest.</param>
    /// <param name="cancellationToken">Cancellation token for the import and persistence work.</param>
    [HttpPost("url")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SubmitUrl(string url, CancellationToken cancellationToken)
    {
        var sameOriginFailure = ValidateSameOriginRequest();
        if (sameOriginFailure is not null) return sameOriginFailure;
        RecordPanel(AdminHarvestViewModel.ImportPanel);
        if (string.IsNullOrWhiteSpace(url))
        {
            SetBanner("URL is required.", isError: true);
            return RedirectToAction(nameof(Index));
        }

        if (!ArchidektApiUrl.TryGetDeckId(url, out var deckId))
        {
            SetBanner("URL must be an Archidekt deck URL.", isError: true);
            return RedirectToAction(nameof(Index));
        }

        var requestedUtc = DateTimeOffset.UtcNow;
        Guid runId;
        using (await _admission.EnterAsync(cancellationToken).ConfigureAwait(false))
        {
            if (_maintenanceRunner.GetStatus().IsRebuildRunning) return RefuseHarvestDuringRebuild();

            runId = await _runStore.InsertQueuedAsync(
                HarvestRunKind.Url,
                durationSeconds: 0,
                url,
                requestedUtc,
                triggerSource: HarvestTriggerSource.Manual,
                cancellationToken).ConfigureAwait(false);
        }

        await _runStore.UpdateStateAsync(
            runId,
            HarvestRunState.Running,
            startedUtc: requestedUtc,
            completedUtc: null,
            decksProcessed: null,
            additionalDecksFound: null,
            errorMessage: null,
            cancellationToken).ConfigureAwait(false);

        try
        {
            var result = await _deckImporter.ImportWithMetadataAsync(url, cancellationToken).ConfigureAwait(false);
            var entries = result.Entries;
            var legality = DeckLegality.Evaluate(entries, result.Metadata);
            if (!legality.IsLegal)
            {
                var rejectedCommanderName = DeckCommanderResolver.ResolveCommanderName(entries);
                var skipReason = legality.SkipReason!;
                await _categoryStore.RejectUrlDeckAsync(
                    ArchidektApiUrl.BuildUrlSource(url),
                    deckId,
                    rejectedCommanderName,
                    result.Metadata,
                    skipReason,
                    cancellationToken).ConfigureAwait(false);
                _logger.LogInformation(
                    "Rejected URL deck {DeckId} because it is {SkipReason}.",
                    deckId,
                    skipReason);

                await _runStore.UpdateStateAsync(
                    runId,
                    HarvestRunState.Failed,
                    startedUtc: null,
                    completedUtc: DateTimeOffset.UtcNow,
                    decksProcessed: null,
                    additionalDecksFound: null,
                    errorMessage: $"Rejected: {skipReason}",
                    cancellationToken).ConfigureAwait(false);

                SetBanner($"Deck rejected ({skipReason}): only legal Commander decks are harvested.", isError: true);
                return RedirectToAction(nameof(Index));
            }

            var persistResult = await _categoryStore.PersistUrlImportDeckAsync(url, entries, cancellationToken).ConfigureAwait(false);
            if (persistResult.Archived)
            {
                await _runStore.UpdateStateAsync(
                    runId,
                    HarvestRunState.Failed,
                    startedUtc: null,
                    completedUtc: DateTimeOffset.UtcNow,
                    decksProcessed: null,
                    additionalDecksFound: null,
                    errorMessage: "Rejected: archived",
                    cancellationToken).ConfigureAwait(false);

                SetBanner("Deck is archived; re-harvest via listings.", isError: true);
                return RedirectToAction(nameof(Index));
            }

            var commanderName = DeckCommanderResolver.ResolveCommanderName(entries);

            await _categoryStore.MarkUrlDeckProcessedAsync(deckId, commanderName, result.Metadata, cancellationToken).ConfigureAwait(false);

            var completedUtc = DateTimeOffset.UtcNow;
            await _runStore.UpdateStateAsync(
                runId,
                HarvestRunState.Succeeded,
                startedUtc: null,
                completedUtc,
                decksProcessed: 1,
                additionalDecksFound: 0,
                errorMessage: null,
                cancellationToken).ConfigureAwait(false);

            SetBanner($"Harvested {commanderName ?? "deck"}: {entries.Count} new observations.");
            return RedirectToAction(nameof(Index));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Harvest URL import failed for {Url}.", url);
            var operatorMessage = exception is InvalidOperationException
                ? "Archidekt rejected the request. See harvest logs for the upstream response."
                : "Import failed. See harvest logs.";

            await _runStore.UpdateStateAsync(
                runId,
                HarvestRunState.Failed,
                startedUtc: null,
                completedUtc: DateTimeOffset.UtcNow,
                decksProcessed: null,
                additionalDecksFound: null,
                errorMessage: operatorMessage,
                cancellationToken).ConfigureAwait(false);

            SetBanner($"Failed to harvest URL: {operatorMessage}", isError: true);
            return RedirectToAction(nameof(Index));
        }
    }

    /// <summary>
    /// Saves the scheduled harvest interval without changing its pause state.
    /// </summary>
    /// <param name="intervalHours">Selected interval in hours, or null to disable the schedule.</param>
    /// <param name="cancellationToken">Cancellation token for the schedule write.</param>
    [HttpPost("schedule")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveSchedule(int? intervalHours, CancellationToken cancellationToken)
    {
        var sameOriginFailure = ValidateSameOriginRequest();
        if (sameOriginFailure is not null) return sameOriginFailure;
        if (intervalHours.HasValue && !AdminHarvestViewModel.AllowedIntervalHours.Contains(intervalHours.Value))
        {
            SetBanner("Invalid interval.", isError: true);
            return RedirectToAction(nameof(Index));
        }

        await _scheduleStore.SaveIntervalAsync(intervalHours, DateTimeOffset.UtcNow, cancellationToken).ConfigureAwait(false);
        await _scheduleCache.ReloadAsync(cancellationToken).ConfigureAwait(false);

        SetBanner("Schedule updated.");
        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// Toggles the paused state for the existing harvest schedule.
    /// </summary>
    /// <param name="paused">Whether scheduled harvests should be paused.</param>
    /// <param name="cancellationToken">Cancellation token for the schedule write.</param>
    [HttpPost("pause")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> PauseSchedule(bool paused, CancellationToken cancellationToken)
    {
        var sameOriginFailure = ValidateSameOriginRequest();
        if (sameOriginFailure is not null) return sameOriginFailure;
        await _scheduleStore.SetPausedAsync(paused, DateTimeOffset.UtcNow, cancellationToken).ConfigureAwait(false);
        await _scheduleCache.ReloadAsync(cancellationToken).ConfigureAwait(false);

        SetBanner(paused ? "Schedule paused." : "Schedule resumed.");
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Saves the operator-selected Archidekt request rate.</summary>
    /// <param name="ratePerMinute">Requested Archidekt requests per minute.</param>
    /// <param name="cancellationToken">Cancellation token for the throttle write.</param>
    [HttpPost("rate")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveRate(int ratePerMinute, CancellationToken cancellationToken)
    {
        var sameOriginFailure = ValidateSameOriginRequest();
        if (sameOriginFailure is not null)
        {
            return sameOriginFailure;
        }
        RecordPanel(AdminHarvestViewModel.RatePanel);

        if (!AdminHarvestViewModel.AllowedRatesPerMinute.Contains(ratePerMinute))
        {
            _logger.LogWarning("Harvest.Throttle.RateRejected ratePerMinute={RatePerMinute}", ratePerMinute);
            SetBanner("Invalid rate.", isError: true);
            return RedirectToAction(nameof(Index));
        }

        // Why: the code ceiling anchors D-11; a guard fact pins the allow-list within it.
        var rate = Math.Min(ratePerMinute, ArchidektThrottle.MaxRatePerMinute);
        await _throttleStore.SaveRateAsync(rate, DateTimeOffset.UtcNow, cancellationToken).ConfigureAwait(false);
        _logger.LogInformation("Harvest.Throttle.RateSaved ratePerMinute={RatePerMinute}", rate);
        SetBanner($"Archidekt rate set to {rate} requests per minute.");
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Clears a rate-limit pause and reloads both scheduler caches.</summary>
    /// <param name="cancellationToken">Cancellation token for the throttle write and cache reloads.</param>
    [HttpPost("resume-schedules")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ResumeSchedules(CancellationToken cancellationToken)
    {
        var sameOriginFailure = ValidateSameOriginRequest();
        if (sameOriginFailure is not null)
        {
            return sameOriginFailure;
        }

        var resumed = await _throttleStore.ResumeAfterRateLimitAsync(DateTimeOffset.UtcNow, cancellationToken).ConfigureAwait(false);
        // Why: the store does not reload caches; a reload after a no-op is harmless.
        await ArchidektCacheJobService.ReloadAllScheduleCachesAsync(_scheduleCache, _updateScheduleCache, cancellationToken).ConfigureAwait(false);
        _logger.LogInformation("Harvest.Throttle.Resumed resumed={Resumed}", resumed);
        SetBanner(resumed ? "Rate-limit pause cleared. Both schedules resumed." : "Schedules are not rate-limited; nothing to resume.");
        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// Saves the update schedule using antiforgery and same-origin validation (A5) because BasicAuth gates this route.
    /// </summary>
    /// <param name="intervalMinutes">The requested update interval, or null to turn it off.</param>
    /// <param name="cancellationToken">Cancellation token for the schedule write.</param>
    [HttpPost("update-schedule")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveUpdateSchedule(int? intervalMinutes, CancellationToken cancellationToken)
    {
        var sameOriginFailure = ValidateSameOriginRequest();
        if (sameOriginFailure is not null) return sameOriginFailure;
        if (!ModelState.IsValid || (intervalMinutes.HasValue && !AdminHarvestViewModel.AllowedUpdateIntervalMinutes.Contains(intervalMinutes.Value)))
        {
            SetBanner("Invalid update interval.", isError: true);
            return RedirectToAction(nameof(Index));
        }

        await _updateScheduleStore.SaveIntervalAsync(intervalMinutes, DateTimeOffset.UtcNow, cancellationToken).ConfigureAwait(false);
        await _updateScheduleCache.ReloadAsync(cancellationToken).ConfigureAwait(false);
        SetBanner("Update schedule updated.");
        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// Sets update scheduling pause state using antiforgery and same-origin validation (A5) because BasicAuth gates this route.
    /// </summary>
    /// <param name="paused">The absolute pause state to persist.</param>
    /// <param name="cancellationToken">Cancellation token for the schedule write.</param>
    [HttpPost("update-pause")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> PauseUpdateSchedule(bool paused, CancellationToken cancellationToken)
    {
        var sameOriginFailure = ValidateSameOriginRequest();
        if (sameOriginFailure is not null) return sameOriginFailure;
        if (!ModelState.IsValid)
        {
            SetBanner("Invalid update schedule request.", isError: true);
            return RedirectToAction(nameof(Index));
        }

        await _updateScheduleStore.SetPausedAsync(paused, DateTimeOffset.UtcNow, cancellationToken).ConfigureAwait(false);
        await _updateScheduleCache.ReloadAsync(cancellationToken).ConfigureAwait(false);
        SetBanner(paused ? "Update schedule paused." : "Update schedule resumed.");
        return RedirectToAction(nameof(Index));
    }

    private IActionResult? ValidateSameOriginRequest()
    {
        return SameOriginRequestValidator.IsValid(Request)
            ? null
            : StatusCode(
                StatusCodes.Status403Forbidden,
                new { Message = "This endpoint only accepts same-origin browser requests." });
    }

    private void RecordPanel(string panel) => TempData[OpenPanelKey] = panel;

    /// <summary>
    /// Stores the banner message and tone so an earlier unread tone never recolors a new message.
    /// </summary>
    private void SetBanner(string message, bool isError = false, string tone = "success")
    {
        TempData[BannerKey] = message;
        TempData[BannerToneKey] = isError ? "danger" : tone;
    }

    /// <summary>Reports active harvest progress and recent-run revision to the polling admin dashboard.</summary>
    private sealed record HarvestStatusPayload(
        string State,
        Guid? JobId,
        string? Kind,
        int DecksProcessed,
        DateTimeOffset? StartedUtc,
        DateTimeOffset? CompletedUtc,
        string? ErrorMessage,
        string RecentRunsRevision);
}
