using System.Diagnostics;
using System.Globalization;
using Microsoft.AspNetCore.Components;
using DeckFlow.Core.Content;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Orchestration;
using DeckFlow.Studio.Services;
using DeckFlow.Studio.ViewModels;

namespace DeckFlow.Studio.Pages;

/// <summary>
/// Code-behind for the Harvest + Distill page (HARV-01). Extracted from the
/// inline @code block (H1 god-component split). Behavior unchanged.
/// </summary>
public partial class Harvest
{
    // ── Injected services ───────────────────────────────────────────────────

    [Inject]
    private ICreatorSuppressionStore CreatorSuppressionStore { get; set; } = default!;

    [Inject]
    private ICreatorIdentityResolver CreatorIdentityResolver { get; set; } = default!;

    [Inject]
    private IYouTubeChannelVideoLister Lister { get; set; } = default!;

    [Inject]
    private IHarvestOrchestrator HarvestOrchestrator { get; set; } = default!;

    [Inject]
    private IContentSourceManager SourceManager { get; set; } = default!;

    [Inject]
    private VideoStatusResolver StatusResolver { get; set; } = default!;

    // Why: Injected now so the inject block is stable; distill wiring lands in Wave 4 (Plan 04).
    [Inject]
    private IDistillOrchestrator DistillOrchestrator { get; set; } = default!;

    [Inject]
    private StudioDistillConfig DistillConfig { get; set; } = default!;

    [Inject]
    private ISkippedVideoStore SkippedStore { get; set; } = default!;

    [Inject]
    private IBlockedVideoStore BlockedStore { get; set; } = default!;

    [Inject]
    private HarvestSessionState SessionState { get; set; } = default!;

    // Why: extracted coordinators (Phase 82 SRP split) — each owns the I/O for one Harvest concern
    // while the page keeps the markup-bound state fields and the busy/error/log wiring around the
    // calls.
    [Inject]
    private HarvestQueueCoordinator QueueCoordinator { get; set; } = default!;

    [Inject]
    private AutoApproveSettingsCoordinator AutoApproveCoordinator { get; set; } = default!;

    [Inject]
    private CreatorManagementCoordinator CreatorCoordinator { get; set; } = default!;

    [Inject]
    private SpendCapCoordinator SpendCapCoordinator { get; set; } = default!;

    [Inject]
    private HarvestJobRunner Runner { get; set; } = default!;

    // ── Section 1 state ─────────────────────────────────────────────────────
    // SRC-02: saved creators for the browse dropdown. Selecting one fills _channelInput; the
    // URL/handle input remains the one-off fallback when no creator is selected.
    private List<CreatorSource> _creators = new();
    private string _selectedCreatorRef { get => SessionState.SelectedCreatorRef; set => SessionState.SelectedCreatorRef = value; }
    // HSEL-01/02: default to not-yet-harvested only (toggle to show all); skipped ids are always
    // excluded from selection. Loaded fresh per browse.
    private bool _showAllVideos { get => SessionState.ShowAllVideos; set => SessionState.ShowAllVideos = value; }
    private HashSet<string> _skippedVideoIds { get => SessionState.SkippedVideoIds; set => SessionState.SkippedVideoIds = value; }
    // SUI-05: browse-list creator filter. Empty string = "All creators". Folded into
    // GetVisibleChannelVideos() so Select-All and the harvested set both respect it (T-62-03).
    private string _browsCreatorFilter { get => SessionState.BrowsCreatorFilter; set => SessionState.BrowsCreatorFilter = value; }
    private string _channelInput { get => SessionState.ChannelInput; set => SessionState.ChannelInput = value; }
    private int _browseLimit { get => SessionState.BrowseLimit; set => SessionState.BrowseLimit = value; }
    private int _browseSkip { get => SessionState.BrowseSkip; set => SessionState.BrowseSkip = value; }
    private bool _isBrowsingChannel;
    private bool _channelBrowseDone { get => SessionState.ChannelBrowseDone; set => SessionState.ChannelBrowseDone = value; }
    private string _channelBrowseError { get => SessionState.ChannelBrowseError; set => SessionState.ChannelBrowseError = value; }
    private List<VideoViewModel> _channelVideos => SessionState.ChannelVideos;
    private bool _allChannelSelected { get => SessionState.AllChannelSelected; set => SessionState.AllChannelSelected = value; }
    // Why: tracks the last successfully-browsed channel URL so harvest can auto-ensure a source
    // for it. Empty string means no channel has been browsed yet in this session.
    private string _lastBrowsedChannel { get => SessionState.LastBrowsedChannel; set => SessionState.LastBrowsedChannel = value; }

    // ── Section 2 state ─────────────────────────────────────────────────────
    private string _pasteQueueText { get => SessionState.PasteQueueText; set => SessionState.PasteQueueText = value; }
    private bool _isAddingToQueue;
    private string _queueAddError { get => SessionState.QueueAddError; set => SessionState.QueueAddError = value; }
    private bool _addToQueueDone { get => SessionState.AddToQueueDone; set => SessionState.AddToQueueDone = value; }
    private int _lastAddCount { get => SessionState.LastAddCount; set => SessionState.LastAddCount = value; }
    private string _lastAddInput { get => SessionState.LastAddInput; set => SessionState.LastAddInput = value; }
    private List<VideoViewModel> _queueVideos => SessionState.QueueVideos;
    private int _queueRowsVersion;
    private bool _allQueueSelected { get => SessionState.AllQueueSelected; set => SessionState.AllQueueSelected = value; }

    // ── Section 3 harvest state ──────────────────────────────────────────────
    private List<string> _logLines { get => SessionState.LogLines; set => SessionState.LogLines = value; }
    private string _blockError { get => SessionState.BlockError; set => SessionState.BlockError = value; }
    private bool _pendingActionError { get => SessionState.PendingActionError; set => SessionState.PendingActionError = value; }
    private HarvestResult? _harvestResult { get => SessionState.HarvestResult; set => SessionState.HarvestResult = value; }
    private int _suppressedGroupCount { get => SessionState.SuppressedGroupCount; set => SessionState.SuppressedGroupCount = value; }
    private bool _harvestCancelled { get => SessionState.HarvestCancelled; set => SessionState.HarvestCancelled = value; }

    // ── One-click harvest→auto-distill→auto-approve outcome (AUTO-01 / D-11) ─────────────────
    // The single per-video outcome summary card reads these. Every count maps to a canonical source:
    //   N harvested        = _outcomeHarvestReadyCount (ListPendingDistillAsync ∩ selected)
    //   M distilled        = DistillResult.VideosDistilled
    //   K auto-approved    = ApplyAutoApproveAsync return (rows actually flipped to 'approved')
    //   L left-in-review   = M - K
    //   D dropped          = DistillResult.VideosFiltered
    //   F failed (+ ids)   = DistillResult.DistillFailed / FailedVideoIds
    private bool _showOutcomeCard { get => SessionState.ShowOutcomeCard; set => SessionState.ShowOutcomeCard = value; }
    private int _outcomeHarvestReadyCount { get => SessionState.OutcomeHarvestReadyCount; set => SessionState.OutcomeHarvestReadyCount = value; }
    private int _outcomeAutoApprovedCount { get => SessionState.OutcomeAutoApprovedCount; set => SessionState.OutcomeAutoApprovedCount = value; }
    private DistillResult? _oneClickDistillResult { get => SessionState.OneClickDistillResult; set => SessionState.OneClickDistillResult = value; }
    // Why: subscription-only inline distill (D-08 AMENDED). On a metered provider the one-click
    // action harvests but does NOT distill — it surfaces this message and points to the manual section.
    private string _oneClickMeteredMessage { get => SessionState.OneClickMeteredMessage; set => SessionState.OneClickMeteredMessage = value; }

    // ── Section 4 distill state ──────────────────────────────────────────────
    // Cap display (D-02): loaded at page init and refreshed after distill.
    private decimal _monthlyCap;
    private decimal _monthlySpent;
    private string _capRaiseInput = string.Empty;

    // Auto-approve settings (D-04/D-05/D-06/D-07): persisted on/off + clip cutoff. Loaded at page
    // init from AutoApproveSettingsStore, saved on commit (not keystroke). Default ON/5.
    private AutoApproveSettings _autoApproveSettings = AutoApproveSettings.Default;

    // Re-distill double-confirm (T-45-10 / Pitfall 3).
    // _redistillCheck1: "Re-distill already-distilled videos"
    // _redistillCheck2: "Yes, I understand — overwrite existing distill output"
    // redistillConfirmed (computed in markup): _redistillCheck1 && _redistillCheck2
    private bool _redistillCheck1;
    private bool _redistillCheck2;

    // Stage A dry-run state.
    private bool _distillDryRunInFlight;
    private List<string> _distillLogLines { get => SessionState.DistillLogLines; set => SessionState.DistillLogLines = value; }
    private DistillResult? _distillDryRunResult { get => SessionState.DistillDryRunResult; set => SessionState.DistillDryRunResult = value; }
    private CancellationTokenSource? _distillDryRunCts;

    // Stage B live-distill state.
    private bool _distillSpendConfirmed;
    private bool _distillLiveInFlight;
    private DistillResult? _distillLiveResult { get => SessionState.DistillLiveResult; set => SessionState.DistillLiveResult = value; }
    private bool _distillCancelled { get => SessionState.DistillCancelled; set => SessionState.DistillCancelled = value; }

    // Stage B timing (quick task 260615-t7m): live elapsed clock + total time after completion.
    private Stopwatch? _distillStopwatch;
    private TimeSpan? _distillTotalElapsed { get => SessionState.DistillTotalElapsed; set => SessionState.DistillTotalElapsed = value; }
    private CancellationTokenSource? _distillTickerCts;

    // DB-backed pending-distill loader (quick task 260615-p4d): survives an app/circuit
    // restart so harvested-but-not-distilled videos can be selected without re-browsing.
    private List<VideoViewModel> _pendingDistillVideos { get => SessionState.PendingDistillVideos; set => SessionState.PendingDistillVideos = value; }
    private bool _pendingLoaded { get => SessionState.PendingLoaded; set => SessionState.PendingLoaded = value; }
    private bool _pendingLoadSettled { get => SessionState.PendingLoadSettled; set => SessionState.PendingLoadSettled = value; }
    private bool _loadingPending;
    private bool _allPendingSelected { get => SessionState.AllPendingSelected; set => SessionState.AllPendingSelected = value; }
    private string _pendingDistillMessage { get => SessionState.PendingDistillMessage; set => SessionState.PendingDistillMessage = value; }
    // Why: page-owned requests must stop writing to circuit state when their component is disposed.
    private bool _disposed;
    private bool _initializationComplete;
    private bool _suppressionBlocked;
    private string _suppressionBlockedMessage = string.Empty;
    private bool IsBusy => _disposed || Runner.IsRunning || _isBrowsingChannel || _isAddingToQueue || _loadingPending;

    // ── Section 1: Channel or Playlist Browse (HARV-01) ────────────────────
    private async Task BrowseChannelAsync()
    {
        if (IsBusy || string.IsNullOrWhiteSpace(_channelInput))
        {
            return;
        }

        _isBrowsingChannel = true;
        _channelBrowseError = string.Empty;
        var input = _channelInput.Trim();
        // Why: detect a playlist URL by the presence of "list=" or "playlist?" in the input.
        // Channel URLs and handles never contain these tokens.
        var isPlaylist = input.Contains("list=", StringComparison.OrdinalIgnoreCase)
            || input.Contains("playlist?", StringComparison.OrdinalIgnoreCase);

        var pageToken = Cts.Token;
        var eligibilityVersion = SessionState.PendingEligibilityVersion;
        try
        {
            // Why: Task.Run moves the lister off the Blazor sync context (Pattern 2 — Pitfall 1).
            // AngleSharp requires serialized access; lister enforces SemaphoreSlim(1) internally.
            var videos = await Task.Run(
                () => isPlaylist
                    ? Lister.ListPlaylistAsync(input, _browseLimit, _browseSkip, pageToken)
                    : Lister.ListRecentAsync(input, _browseLimit, _browseSkip, pageToken),
                pageToken);

            pageToken.ThrowIfCancellationRequested();
            // P87: stamp creator provenance onto the browsed rows ONLY when the browse target still
            // matches the picked creator (and it's a channel, not a playlist). If the operator picked
            // creator A then edited the input to channel B before browsing, the refs no longer match,
            // so B's rows carry null provenance and cannot mislink to A at harvest.
            var browseCreatorRef = !isPlaylist
                && !string.IsNullOrEmpty(_selectedCreatorRef)
                && string.Equals(
                    CreatorSourceStore.NormalizeChannelRef(input),
                    CreatorSourceStore.NormalizeChannelRef(_selectedCreatorRef),
                    StringComparison.Ordinal)
                ? _selectedCreatorRef
                : null;

            // Why: keep the previous result available until all badges and exclusions are resolved.
            var candidates = new List<VideoViewModel>();
            // Resolve badges for each video at list-build time (HARV-03).
            foreach (var v in videos)
            {
                var status = await StatusResolver.ResolveStatusAsync(v.VideoId, pageToken);
                pageToken.ThrowIfCancellationRequested();
                candidates.Add(new VideoViewModel(v.VideoId, v.Url, v.Title, v.PublishedUtc, status, v.ChannelId, v.ChannelTitle)
                {
                    CreatorRef = browseCreatorRef,
                    BrowseSource = isPlaylist ? null : input,
                });
            }

            HashSet<string> skippedIds;
            // HSEL-02: load the skip set so skipped candidates are filtered out of selection.
            // Own try/catch — a store failure must NOT reach the browse catch, whose message
            // includes ex.Message and could leak the content-kb.db path (D-07). On failure the
            // filter just doesn't hide skips this round (non-fatal).
            try
            {
                skippedIds = await LoadSkippedVideoIdsAsync(pageToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception)
            {
                skippedIds = new();
            }

            pageToken.ThrowIfCancellationRequested();

            SessionState.ChannelVideos = candidates;
            _skippedVideoIds = skippedIds;
            SessionState.BrowseEligibilityVersion = eligibilityVersion;
            // SUI-05: reset creator filter when browsing a new channel so stale A-filter doesn't carry over.
            _browsCreatorFilter = string.Empty;
            _allChannelSelected = false;
            // Why: record last successfully-browsed channel (not playlist) so it can serve as
            // a fallback source hint for videos that lack ChannelId. Do NOT overwrite with a
            // playlist URL — a playlist spans channels and is not a valid channel source URL.
            if (!isPlaylist)
            {
                _lastBrowsedChannel = input;
            }

            _channelBrowseDone = true;
        }
        catch (Exception) when (pageToken.IsCancellationRequested) { }
        catch (OperationCanceledException)
        {
            _channelBrowseError = "Browse was cancelled.";
        }
        catch (Exception ex)
        {
            _channelBrowseError = $"Could not fetch — {ex.Message}. Check the URL format and try again.";
        }
        finally
        {
            _isBrowsingChannel = false;
        }
    }

    // HSEL-01/02 (Codex HIGH): the single canonical visible projection. Default shows only
    // not-yet-harvested videos; "Show all" reveals every status; skipped ids are ALWAYS excluded.
    // SUI-05: creator filter also folded in here (T-62-03) so Select-All and the harvested set
    // both respect it — a row hidden by creator filter can never be harvested.
    // Rendering, Select-All, and the harvested set all route through this so a row hidden by the
    // filter or by skip can never be harvested even if it was selected before being hidden.
    private IReadOnlyList<VideoViewModel> GetVisibleChannelVideos()
        => HarvestPlanner.FilterVisibleChannelVideos(
            _channelVideos, _skippedVideoIds, _showAllVideos, _browsCreatorFilter);

    // Markup-facing alias for the canonical visible projection (render loop + empty-state gate).
    private IReadOnlyList<VideoViewModel> VisibleChannelVideos => GetVisibleChannelVideos();

    // ── Currency formatting ─────────────────────────────────────────────────
    // Why: each call site renders immediately after a literal dollar sign, so ambient CurrentCulture
    // could let a comma-decimal locale make a decimal amount read as a thousands separator.
    /// <summary>Formats a USD amount with two culture-invariant decimal places.</summary>
    private static string Usd2(decimal value) => value.ToString("F2", CultureInfo.InvariantCulture);

    /// <summary>Formats a USD amount with four culture-invariant decimal places.</summary>
    private static string Usd4(decimal value) => value.ToString("F4", CultureInfo.InvariantCulture);

    // Skipped/blocked rows for the browsed creator — surfaced only under the "Show hidden" toggle,
    // for un-skip / un-block. Kept out of the harvestable list so a hidden row can never be harvested.
    private bool _showHiddenVideos { get => SessionState.ShowHiddenVideos; set => SessionState.ShowHiddenVideos = value; }

    private IReadOnlyList<VideoViewModel> HiddenChannelVideos =>
        HarvestPlanner.FilterHiddenChannelVideos(_channelVideos, _skippedVideoIds, _browsCreatorFilter);

    // Un-skip a browsed row: drop it from the skip list so it returns to the harvest list. Non-fatal.
    private async Task UnskipVideoAsync(VideoViewModel vm)
    {
        if (IsBusy)
        {
            return;
        }

        _blockError = string.Empty;
        try
        {
            var removed = await SkippedStore.RemoveSkipAsync(vm.VideoId);
            _skippedVideoIds.Remove(vm.VideoId);
            if (removed)
            {
                SessionState.InvalidatePendingEligibility();
            }

            await RefreshBadgesAsync(new[] { vm.VideoId });
        }
        catch (Exception)
        {
            _blockError = "Could not un-skip the video. Try again.";
        }

        await InvokeAsync(StateHasChanged);
    }

    // Un-block a browsed row via the maintenance orchestrator, then re-resolve its badge.
    private async Task UnblockVideoRowAsync(VideoViewModel vm)
    {
        if (IsBusy)
        {
            return;
        }

        _blockError = string.Empty;
        using var unblockCts = new CancellationTokenSource();

        try
        {
            var result = await Task.Run(
                () => CreatorCoordinator.UnblockVideoAsync(vm.VideoId, progress: null, unblockCts.Token),
                unblockCts.Token);

            if (result.Success)
            {
                SessionState.InvalidatePendingEligibility();
                await RefreshBadgesAsync(new[] { vm.VideoId });
            }
            else
            {
                _blockError = !string.IsNullOrWhiteSpace(result.Message)
                    ? result.Message
                    : "Unblock failed — try again.";
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception)
        {
            _blockError = "Unblock failed — try again.";
        }
        finally
        {
            await InvokeAsync(StateHasChanged);
        }
    }

    private void ToggleAllChannelSelections()
    {
        _allChannelSelected = !_allChannelSelected;
        foreach (var vm in GetVisibleChannelVideos())
        {
            vm.Selected = _allChannelSelected;
        }
    }

    // HSEL-02: skip a candidate so it no longer surfaces in selection. Distinct from Block —
    // writes only the skip list (no artifact delete, no blocklist).
    private async Task SkipVideoAsync(VideoViewModel vm)
    {
        if (IsBusy)
        {
            return;
        }

        try
        {
            await SkippedStore.AddSkipAsync(vm.VideoId, null);
            // Why: once the row action succeeds, any earlier row-action error is stale.
            _blockError = string.Empty;
            _pendingActionError = false;
            _skippedVideoIds.Add(vm.VideoId);
            vm.Selected = false;
            RemovePendingVideo(vm.VideoId);
        }
        catch (Exception)
        {
            // Why: never echo exception.Message (may leak the DB path) — generic operator-safe copy only.
            _pendingActionError = _pendingDistillVideos.Contains(vm);
            _blockError = "Could not skip the video. Try again.";
        }

        await InvokeAsync(StateHasChanged);
    }

    // ── Section 2: URL/ID Paste Queue (HARV-02) ─────────────────────────────
    private async Task AddToQueueAsync()
    {
        if (IsBusy || string.IsNullOrWhiteSpace(_pasteQueueText))
        {
            return;
        }

        _addToQueueDone = false;
        _lastAddCount = 0;
        var pasteAtStart = _pasteQueueText;
        _lastAddInput = pasteAtStart;

        var rawLines = _pasteQueueText
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();

        if (rawLines.Count == 0)
        {
            return;
        }

        _isAddingToQueue = true;
        _queueAddError = string.Empty;

        var pageToken = Cts.Token;
        try
        {
            // Why: paste parsing (playlist-vs-single-video classification via YouTubeUrlClassifier,
            // playlist expansion, id resolution) lives in HarvestQueueCoordinator.FetchQueueAdditionsAsync
            // (Phase 82 SRP split). The watch?v=…&list=… single-video fix (main) is enforced there.
            var limit = _browseLimit;
            var result = await QueueCoordinator.FetchQueueAdditionsAsync(rawLines, _queueVideos, limit, pageToken);
            pageToken.ThrowIfCancellationRequested();
            _queueVideos.AddRange(result.AddedVideos);
            _queueRowsVersion++;
            _lastAddCount = result.AddedCount;
            _pasteQueueText = string.Empty;
        }
        catch (Exception) when (pageToken.IsCancellationRequested) { }
        catch (ArgumentException ex)
        {
            // Why: GetByIdsAsync throws ArgumentException on unparseable input (T-45-06).
            _queueAddError = $"Could not fetch — {ex.Message}";
        }
        catch (OperationCanceledException)
        {
            _queueAddError = "Queue add was cancelled.";
        }
        catch (Exception ex)
        {
            _queueAddError = $"Could not fetch — {ex.Message}";
        }
        finally
        {
            _isAddingToQueue = false;
            if (!pageToken.IsCancellationRequested)
            {
                _addToQueueDone = true;
                _allQueueSelected = false;
            }
        }
    }

    private void RemoveFromQueue(VideoViewModel vm)
    {
        QueueCoordinator.RemoveFromQueue(_queueVideos, vm);
        _queueRowsVersion++;
    }

    private void ToggleAllQueueSelections()
    {
        _allQueueSelected = QueueCoordinator.ToggleAllQueueSelections(_queueVideos, _allQueueSelected);
    }

    // ── Section 3: Harvest Trigger (HARV-04) ────────────────────────────────
    private IReadOnlyList<VideoViewModel> GetAllSelectedVideos()
        // Codex HIGH: only VISIBLE channel videos count — a row selected then hidden by the
        // unharvested filter or by skip must not be harvested.
        => HarvestPlanner.CombineSelected(GetVisibleChannelVideos(), _queueVideos);

    // ── DB-backed pending-distill loader (quick task 260615-p4d) ─────────────

    /// <summary>
    /// Combines the session-selected videos with the selected DB-backed pending-distill videos,
    /// de-duplicating by VideoId so a video that is both browsed and pending counts once.
    /// Used by the Distill section only — the Harvest section keeps <see cref="GetAllSelectedVideos"/>.
    /// </summary>
    private IReadOnlyList<VideoViewModel> GetAllSelectedForDistill()
        => HarvestPlanner.CombineForDistill(GetAllSelectedVideos(), _pendingDistillVideos);

    /// <summary>
    /// Loads harvested-but-not-yet-distilled videos across all enabled sources from the local DB so
    /// the operator can distill them after an app/circuit restart without re-browsing a channel.
    /// </summary>
    private Task LoadPendingDistillAsync() => LoadPendingDistillAndReadSkippedIdsAsync();

    private async Task<HashSet<string>?> LoadPendingDistillAndReadSkippedIdsAsync()
    {
        if (IsBusy)
        {
            return null;
        }

        var completion = SessionState.LastRunnerCompletion;
        var eligibilityVersion = SessionState.PendingEligibilityVersion;
        _loadingPending = true;
        _pendingLoadSettled = false;
        _pendingDistillMessage = string.Empty;

        // Why: the DB read follows the page lifetime independently of any running distill operation.
        var pageToken = Cts.Token;
        try
        {
            var pending = await Task.Run(
                () => DistillOrchestrator.ListPendingDistillAsync(pageToken),
                pageToken);
            pageToken.ThrowIfCancellationRequested();

            // Why: the pending projection tracks distill status. Operator exclusions live in the skip and block stores.
            var skippedIds = await LoadSkippedVideoIdsAsync(pageToken);
            var blocked = await BlockedStore.ListBlockedAsync(pageToken);
            var blockedIds = blocked.Select(v => v.YoutubeVideoId).ToHashSet(StringComparer.Ordinal);

            pageToken.ThrowIfCancellationRequested();
            _pendingDistillVideos = pending
                .Where(p => !skippedIds.Contains(p.YoutubeVideoId!) && !blockedIds.Contains(p.YoutubeVideoId!))
                .Select(
                    p => new VideoViewModel(
                        p.YoutubeVideoId!,
                        p.VideoUrl,
                        p.Title,
                        p.PublishedUtc,
                        VideoStatusMapping.FromPendingDistillStatus(p.DistillStatus))
                    {
                        Selected = false,
                        StatusReason = p.DistillReason,
                    })
                .ToList();
            SessionState.PendingRowsCompletion = completion;
            SessionState.PendingRowsEligibilityVersion = eligibilityVersion;
            _pendingLoaded = true;
            _pendingLoadSettled = true;
            _allPendingSelected = false;
            return skippedIds;
        }
        catch (Exception) when (pageToken.IsCancellationRequested) { }
        catch (OperationCanceledException)
        {
            _pendingLoadSettled = true;
            _pendingDistillMessage = "Loading pending-distill videos was cancelled.";
        }
        catch (Exception ex)
        {
            _pendingLoadSettled = true;
            _pendingDistillMessage = $"Could not load pending-distill videos — {ex.Message}";
        }
        finally
        {
            _loadingPending = false;
            if (!pageToken.IsCancellationRequested)
            {
                await InvokeAsync(StateHasChanged);
            }
        }

        return null;
    }

    private async Task<HashSet<string>> LoadSkippedVideoIdsAsync(CancellationToken pageToken)
    {
        var skipped = await SkippedStore.ListSkippedAsync(pageToken);
        return skipped.Select(v => v.YoutubeVideoId).ToHashSet(StringComparer.Ordinal);
    }

    private void RemovePendingVideo(string videoId)
    {
        if (_pendingDistillVideos.RemoveAll(v => v.VideoId == videoId) == 0)
        {
            return;
        }

        _allPendingSelected = _pendingDistillVideos.Count > 0 && _pendingDistillVideos.All(v => v.Selected);
        if (_pendingDistillVideos.Count == 0)
        {
            _pendingLoadSettled = true;
            _pendingDistillMessage = string.Empty;
        }
    }

    private void ToggleAllPendingSelections()
    {
        _allPendingSelected = QueueCoordinator.ToggleAllQueueSelections(_pendingDistillVideos, _allPendingSelected);
    }

    private async Task HarvestSelectedAsync()
    {
        if (Runner.IsRunning || _suppressionBlocked)
        {
            return;
        }

        var selectedVideos = GetAllSelectedVideos();
        if (selectedVideos.Count == 0)
        {
            return;
        }

        _logLines.Clear();
        _harvestResult = null;
        _harvestCancelled = false;
        // Clear any prior one-click outcome so the plain harvest path shows only its own status.
        _showOutcomeCard = false;
        _oneClickMeteredMessage = string.Empty;

        try
        {
            await Runner.RunAsync(
                HarvestJobKind.Harvest,
                ct => RunHarvestCoreAsync(selectedVideos, BuildHarvestProgress(), ct));
        }
        catch (OperationCanceledException)
        {
            _logLines.Add("Harvest cancelled.");
            _harvestCancelled = true;
        }
        finally
        {
            await InvokeAsync(StateHasChanged);
        }
    }

    /// <summary>
    /// One-click harvest → auto-distill (subscription only) → auto-approve (AUTO-01 / AUTO-02).
    /// SUBSCRIPTION path: harvest, then distill exactly the harvest-ready ids returned by
    /// <c>ListPendingDistillAsync</c> ∩ selected (D-10 / HIGH #2), then apply the shared auto-approve
    /// step. METERED path (D-08 AMENDED): harvest only — Core refuses live metered distill
    /// (ContentKbOrchestrator.cs:244), so this surfaces a requires-subscription message and points the
    /// operator to the manual Distill section, with no DistillAsync or approval call (SC4).
    /// </summary>
    private async Task HarvestAndAutoDistillAsync()
    {
        if (Runner.IsRunning || _suppressionBlocked)
        {
            return;
        }

        var selectedVideos = GetAllSelectedVideos();
        if (selectedVideos.Count == 0)
        {
            return;
        }

        _logLines.Clear();
        _harvestResult = null;
        _harvestCancelled = false;
        _showOutcomeCard = false;
        _oneClickDistillResult = null;
        _oneClickMeteredMessage = string.Empty;
        _outcomeHarvestReadyCount = 0;
        _outcomeAutoApprovedCount = 0;
        var selectedIds = selectedVideos.Select(v => v.VideoId).ToList();

        try
        {
            await Runner.RunAsync<object?>(
                HarvestJobKind.HarvestAndAutoDistill,
                async ct =>
                {
                    var progress = BuildHarvestProgress();

                    // (2) Always harvest first — both paths run the harvest body.
                    var harvestOk = await RunHarvestCoreAsync(selectedVideos, progress, ct);

                    // (1) D-08 GATE: a metered provider does NOT live-distill (Core refuses at line 244).
                    // Surface the requires-subscription message and stop before distill — no silent spend.
                    if (!DistillConfig.IsSubscriptionProvider)
                    {
                        var skipped = _suppressedGroupCount > 0
                            ? $"; {_suppressedGroupCount} suppressed creator group(s) skipped"
                            : string.Empty;
                        _oneClickMeteredMessage = harvestOk
                            ? $"Live distill requires a subscription provider. Harvest completed{skipped}; use the Distill section below to preview/confirm."
                            : $"Live distill requires a subscription provider. Harvest did not complete{skipped}; use the Distill section below to preview/confirm.";
                        return null;
                    }

                    if (!harvestOk)
                    {
                        // Harvest itself failed/partial — the harvest status line already explains; do not distill.
                        return null;
                    }

                    // (3) Obtain harvest-ready ids: ListPendingDistillAsync ∩ selected (HIGH #2). Excludes
                    // skipped/no-caption and already-distilled videos (which are not pending-distill).
                    var harvestReadyIds = await DetermineHarvestReadyIdsAsync(selectedIds, ct);
                    _outcomeHarvestReadyCount = harvestReadyIds.Count;

                    if (harvestReadyIds.Count == 0)
                    {
                        // Nothing distillable — show the outcome card with harvested/0-distilled and stop.
                        _oneClickDistillResult = new DistillResult { Success = true };
                        _showOutcomeCard = true;
                        return null;
                    }

                    // (4)+(5): distill inline then apply the shared auto-approve step (extracted, Phase 82).
                    await RunOneClickDistillAndApproveAsync(harvestReadyIds, ct);

                    await RefreshCapDisplayAsync();
                    return null;
                });
        }
        catch (OperationCanceledException)
        {
            _logLines.Add("Harvest + Auto-distill cancelled.");
            _harvestCancelled = true;
        }
        finally
        {
            // Why: refresh the pending-distill list AFTER the runner clears IsRunning. Called mid-
            // operation it no-ops (LoadPendingDistillAsync guards on IsBusy), so distilled
            // videos would otherwise linger in the list — and the spinner state — until the page is
            // revisited. Reloading here drops them without a manual navigate-away/back.
            if (_pendingLoaded)
            {
                await LoadPendingDistillAsync();
            }

            await InvokeAsync(StateHasChanged);
        }
    }

    /// <summary>
    /// Step (3) of the one-click harvest→auto-distill flow: resolves the harvest-ready ids —
    /// pending-distill videos (excludes skipped/no-caption/already-distilled) intersected with the
    /// videos selected for this run (HIGH #2).
    /// </summary>
    private async Task<List<string>> DetermineHarvestReadyIdsAsync(IReadOnlyList<string> selectedIds, CancellationToken cancellationToken)
    {
        var pending = await Task.Run(
            () => DistillOrchestrator.ListPendingDistillAsync(cancellationToken),
            cancellationToken);
        var selectedSet = new HashSet<string>(selectedIds, StringComparer.Ordinal);
        return pending
            .Select(p => p.YoutubeVideoId)
            .Where(selectedSet.Contains)
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// Steps (4)+(5) of the one-click harvest→auto-distill flow: distills the harvest-ready ids
    /// inline (subscription path; dryRun:false, redistill:false — one-click never re-distills, the
    /// manual fallback owns the re-distill double-confirm, D-12), then applies the shared
    /// auto-approve step and refreshes badges/pending list.
    /// </summary>
    private async Task RunOneClickDistillAndApproveAsync(IReadOnlyList<string> harvestReadyIds, CancellationToken cancellationToken)
    {
        var distillProgress = new ActionOrchestratorProgress(msg =>
            InvokeAsync(() =>
            {
                try
                {
                    // Runner.AppendLog raises Changed → OnRunnerChanged appends + re-renders.
                    Runner.AppendLog(msg);
                }
                catch (ObjectDisposedException) { }
                catch (InvalidOperationException) { }
            }));

        var result = await Task.Run(
            () => DistillOrchestrator.DistillAsync(
                limit: harvestReadyIds.Count,
                dryRun: false,
                isSubscriptionProvider: true,
                redistill: false,
                videoIds: harvestReadyIds,
                progress: distillProgress,
                cancellationToken: cancellationToken),
            cancellationToken);

        _oneClickDistillResult = result;

        // Shared auto-approve step (D-09): flip >=cutoff distills to 'approved' when enabled.
        _outcomeAutoApprovedCount = await AutoApproveCoordinator.ApplyAutoApproveAsync(result, _autoApproveSettings, cancellationToken);

        _showOutcomeCard = true;

        await RefreshBadgesAsync(harvestReadyIds);
    }

    /// <summary>
    /// Builds the disposal-safe harvest progress sink (T-45-18): marshals log append + render through
    /// InvokeAsync and swallows post-dispose exceptions on a dropped circuit.
    /// </summary>
    private ActionOrchestratorProgress BuildHarvestProgress() =>
        new(msg =>
            InvokeAsync(() =>
            {
                try
                {
                    // Runner.AppendLog raises Changed → OnRunnerChanged appends + re-renders.
                    Runner.AppendLog(msg);
                }
                catch (ObjectDisposedException) { }
                catch (InvalidOperationException) { }
            }));

    /// <summary>
    /// Runs the harvest body (resolve channel per video, group, EnsureYoutubeSource + HarvestAsync per
    /// group, continue-on-failure) for the supplied selected videos, sets <see cref="_harvestResult"/>,
    /// and refreshes badges on success. Shared by the plain "Harvest Selected" and one-click paths.
    /// Caller owns the runner guard and OperationCanceledException handling.
    /// </summary>
    /// <returns><c>true</c> when the harvest completed successfully; otherwise <c>false</c>.</returns>
    private async Task<bool> RunHarvestCoreAsync(
        IReadOnlyList<VideoViewModel> selectedVideos,
        ActionOrchestratorProgress progress,
        CancellationToken cancellationToken)
    {
        _suppressedGroupCount = 0;
        // Resolve a channel URL and name for each selected video.
        // Videos from the explicit-id queue carry ChannelId from YouTube metadata;
        // browsed videos carry ChannelId from the playlist/channel feed.
        // _lastBrowsedChannel is a fallback for videos without ChannelId.
        // Resolve a channel URL/name per selected video and group by channel so each channel gets
        // exactly one EnsureYoutubeSourceAsync + one HarvestAsync call (pure logic in HarvestPlanner).
        var plan = HarvestPlanner.ResolveChannelGroups(selectedVideos, _lastBrowsedChannel);
        IReadOnlySet<string> suppressedGroupKeys;
        try
        {
            suppressedGroupKeys = await ResolveSuppressedGroupKeysAsync(plan.Groups, selectedVideos, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            Runner.AppendLog("Harvest refused because creator suppression data is unavailable.");
            await InvokeAsync(StateHasChanged);
            return false;
        }

        plan = HarvestPlanner.ExcludeSuppressed(plan, suppressedGroupKeys);
        var groups = plan.Groups;

        if (suppressedGroupKeys.Count > 0)
        {
            _suppressedGroupCount = suppressedGroupKeys.Count;
            Runner.AppendLog($"Skipped {_suppressedGroupCount} suppressed creator group(s).");
        }

        if (groups.Count == 0)
        {
            Runner.AppendLog(suppressedGroupKeys.Count > 0
                ? $"Nothing was harvested; {_suppressedGroupCount} suppressed creator group(s) were skipped."
                : "Could not determine a channel for the selected video(s).");
            await InvokeAsync(StateHasChanged);
            return false;
        }

        if (plan.UnresolvedVideoIds.Count > 0)
        {
            Runner.AppendLog($"Warning: skipping {plan.UnresolvedVideoIds.Count} video(s) with no resolvable channel — ids: {string.Join(", ", plan.UnresolvedVideoIds)}");
        }

        var selectedIds = selectedVideos.Select(v => v.VideoId).ToList().AsReadOnly();

        // Why: Task.Run moves all IO off the Blazor sync context (Pitfall 1).
        _harvestResult = await Task.Run(
            async () =>
            {
                int totalCaptions = 0;
                int totalWhisper = 0;
                int totalSkipped = 0;
                bool anyGroupFailed = false;
                string? firstFailureMessage = null;

                foreach (var group in groups)
                {
                    // Why: EnsureYoutubeSourceAsync creates or re-enables the content source
                    // for each channel so each group's harvest has a valid sourceId.
                    var src = await SourceManager.EnsureYoutubeSourceAsync(
                        group.ChannelUrl,
                        group.ChannelName,
                        progress,
                        cancellationToken).ConfigureAwait(false);

                    if (!src.Success || src.Id is null)
                    {
                        anyGroupFailed = true;
                        firstFailureMessage ??= src.Message ?? $"Could not ensure a content source for {group.ChannelUrl}.";
                        continue;
                    }

                    // P87: link the curated creator to the ensured content source (single idempotent
                    // update keyed by creator id) so /creators shows it linked with the canonical slug.
                    // Best-effort and keyed by provenance carried on the browsed rows — a link failure
                    // or an unrecognized ref must never fail the harvest.
                    if (group.CreatorRef is not null && src.Slug is not null)
                    {
                        try
                        {
                            await CreatorCoordinator.LinkCreatorToSourceAsync(
                                group.CreatorRef, src.Id.Value, src.Slug, cancellationToken).ConfigureAwait(false);
                        }
                        catch (Exception)
                        {
                            // Non-fatal: linking is a convenience; the harvest itself proceeds.
                        }
                    }

                    var r = await HarvestOrchestrator.HarvestAsync(
                        limit: group.VideoIds.Count,
                        videoIds: group.VideoIds,
                        sourceId: src.Id,
                        progress: progress,
                        cancellationToken: cancellationToken).ConfigureAwait(false);

                    if (!r.Success)
                    {
                        anyGroupFailed = true;
                        firstFailureMessage ??= r.Message;
                    }

                    totalCaptions += r.Captions;
                    totalWhisper += r.Whisper;
                    totalSkipped += r.SkippedNoCaptions;
                }

                return new HarvestResult
                {
                    Success = !anyGroupFailed && groups.Count > 0,
                    Captions = totalCaptions,
                    Whisper = totalWhisper,
                    SkippedNoCaptions = totalSkipped,
                    Message = anyGroupFailed ? firstFailureMessage : null,
                };
            },
            cancellationToken);

        // Re-resolve badges for harvested videos to reflect new DB state.
        if (_harvestResult.Success)
        {
            await RefreshBadgesAsync(selectedIds);
        }

        return _harvestResult.Success;
    }

    private async Task<IReadOnlySet<string>> ResolveSuppressedGroupKeysAsync(
        IReadOnlyList<HarvestChannelGroup> groups,
        IReadOnlyList<VideoViewModel> selectedVideos,
        CancellationToken cancellationToken)
    {
        var suppressed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var creators = await CreatorCoordinator.ListCreatorsAsync(cancellationToken);
        var creatorsByChannel = creators.Select((creator, index) => (creator, index))
            .ToLookup(entry => CreatorSourceStore.NormalizeChannelRef(entry.creator.ChannelRef));
        var groupRepresentations = groups.Select(group => new
        {
            Group = group,
            PrimaryRepresentations = new[]
                {
                    group.CreatorRef,
                    group.ChannelName,
                    CreatorNameResolver.FromChannelTitle(group.ChannelName),
                    group.ChannelUrl,
                }
                .Concat(new[] { group.CreatorRef, group.ChannelUrl }
                    .OfType<string>()
                    .Select(CreatorSourceStore.NormalizeChannelRef)
                    .Distinct(StringComparer.Ordinal)
                    .SelectMany(reference => creatorsByChannel[reference])
                    .OrderBy(entry => entry.index)
                    .Select(entry => entry.creator.DisplayName))
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .OfType<string>()
                .Distinct(CreatorSuppressionMatcher.ValueComparer)
                .ToList(),
            BrowseSources = selectedVideos
                .Where(video => group.VideoIds.Contains(video.VideoId, StringComparer.Ordinal))
                .Select(video => video.BrowseSource)
                .Where(source => !string.IsNullOrWhiteSpace(source))
                .OfType<string>()
                .Distinct(CreatorSuppressionMatcher.ValueComparer)
                .ToList(),
        }).ToList();
        var representations = groupRepresentations.SelectMany(entry => entry.PrimaryRepresentations.Concat(entry.BrowseSources)).Distinct(CreatorSuppressionMatcher.ValueComparer).ToList();
        var identities = await CreatorIdentityResolver.ResolveManyAsync(representations, cancellationToken);
        // Why: browse sources are always checked so suppression never depends on whether a lookalike primary resolves (only widens).
        var candidates = groupRepresentations.Select(entry => new
        {
            entry.Group,
            Representations = entry.PrimaryRepresentations.Concat(entry.BrowseSources).Distinct(CreatorSuppressionMatcher.ValueComparer).ToList(),
        }).ToList();
        var filter = new CreatorSuppressionFilter(CreatorSuppressionStore, new Lazy<ICreatorIdentityResolver>(() => new ResolvedCreatorIdentityResolver(identities)));
        var allowed = (await filter.GetUnsuppressedAsync(candidates.SelectMany(entry => entry.Representations).Distinct(CreatorSuppressionMatcher.ValueComparer).ToList(), cancellationToken)).ToHashSet(CreatorSuppressionMatcher.ValueComparer);
        foreach (var entry in candidates)
        {
            if (entry.Representations.Any(representation => !allowed.Contains(representation))) suppressed.Add(entry.Group.ChannelUrl);
        }

        return suppressed;
    }

    private sealed class ResolvedCreatorIdentityResolver(IReadOnlyDictionary<string, CreatorIdentity?> identities) : ICreatorIdentityResolver
    {
        public Task<CreatorIdentity?> ResolveAsync(string anyRepresentation, CancellationToken cancellationToken = default)
            => Task.FromResult(identities.GetValueOrDefault(anyRepresentation));

        public Task<IReadOnlyDictionary<string, CreatorIdentity?>> ResolveManyAsync(IReadOnlyCollection<string> representations, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyDictionary<string, CreatorIdentity?>>(representations.ToDictionary(representation => representation, representation => identities.GetValueOrDefault(representation), CreatorSuppressionMatcher.ValueComparer));
    }

    private void CancelOperation()
    {
        Runner.Cancel();
    }

    private void CancelDryRun()
    {
        _distillDryRunCts?.Cancel();
    }

    // ── Section 4: Distill Spend Gate (HARV-05) ─────────────────────────────

    /// <summary>
    /// Loads monthly cap and current-month spend at page init (D-02).
    /// </summary>
    protected override async Task OnInitializedAsync()
    {
        SessionState.ObserveRunner(Runner);
        Runner.Changed += OnRunnerChanged;
        var completion = SessionState.LastRunnerCompletion;
        var logKind = Runner.CurrentKind;
        // Reconnect: seed the pane for whatever job is running so the live log reappears on return.
        // Why: an unobserved completion also needs the final log, even after the runner goes idle.
        if (logKind is null && !ReferenceEquals(completion, SessionState.ObservedLogCompletion))
        {
            logKind = completion?.Kind;
            SessionState.ObservedLogCompletion = completion;
        }

        if (logKind is not null)
        {
            if (logKind == HarvestJobKind.LiveDistill)
            {
                _distillLogLines = Runner.Log.ToList();
            }
            else
            {
                _logLines = Runner.Log.ToList();
            }
        }

        try
        {
            // Why: This discarded read is the fail-closed availability probe, matching the CLI suppression-readable check.
            await CreatorSuppressionStore.ListAsync();
        }
        catch (Exception)
        {
            _suppressionBlocked = true;
            _suppressionBlockedMessage = "Harvest is blocked because creator suppression data is unavailable.";
            _initializationComplete = true;
            return;
        }

        try
        {
            await RefreshCapDisplayAsync();
            // Why: persisted auto-approve settings (D-07) — load once at init so the panel reflects
            // the operator's last choice across Studio restarts.
            _autoApproveSettings = AutoApproveCoordinator.Load();
            await LoadCreatorsAsync();
            // Why: populate the distill list on arrival so harvested-but-not-distilled videos are
            // visible without a separate click. Non-fatal — LoadPendingDistillAsync swallows failures.
            // Why: subsequent visits within the circuit preserve the loaded rows and their selections.
            var pendingEligibilityVersion = SessionState.PendingEligibilityVersion;
            HashSet<string>? skippedIds = null;
            if ((!_pendingLoaded && !_pendingLoadSettled)
                || !ReferenceEquals(SessionState.LastRunnerCompletion, SessionState.PendingRowsCompletion)
                || pendingEligibilityVersion != SessionState.PendingRowsEligibilityVersion)
            {
                skippedIds = await LoadPendingDistillAndReadSkippedIdsAsync();
            }

            var eligibilityVersion = SessionState.PendingEligibilityVersion;
            // Why: exclusions changed elsewhere can leave the cached skip set and badges stale.
            // Why: unchanged eligibility lets the circuit restore the browse rows and selections as-is.
            if (!_disposed && _channelVideos.Count > 0 && eligibilityVersion != SessionState.BrowseEligibilityVersion)
            {
                await RefreshCachedBrowseAsync(
                    eligibilityVersion,
                    Cts.Token,
                    pendingEligibilityVersion == eligibilityVersion ? skippedIds : null);
            }
        }
        finally
        {
            _initializationComplete = true;
        }
    }

    // Runner event: append the single new line (O(1)) to the pane owned by the running job kind,
    // then re-render. A null line is a running-state transition (start/finish) — render only.
    private void OnRunnerChanged(string? line)
    {
        if (_disposed)
        {
            return;
        }

        if (line is null && !Runner.IsRunning)
        {
            SessionState.ObservedLogCompletion = SessionState.LastRunnerCompletion;
        }

        if (line is not null)
        {
            if (Runner.CurrentKind == HarvestJobKind.LiveDistill)
            {
                _distillLogLines.Add(line);
            }
            else
            {
                _logLines.Add(line);
            }
        }

        try
        {
            _ = InvokeAsync(StateHasChanged);
        }
        catch (ObjectDisposedException) { }
        catch (InvalidOperationException) { }
    }

    /// <summary>
    /// Loads the saved creators for the browse dropdown (SRC-02). Failure is non-fatal — the
    /// paste-URL fallback always remains usable, so a load error just leaves the dropdown empty.
    /// </summary>
    private async Task LoadCreatorsAsync()
    {
        _creators = await CreatorCoordinator.LoadCreatorsAsync();
    }

    /// <summary>
    /// SRC-02: when a creator is picked, fill the browse target with its channel ref. The empty
    /// option ("paste a URL instead") leaves <see cref="_channelInput"/> for manual entry.
    /// </summary>
    private void OnCreatorSelected(ChangeEventArgs args)
    {
        _selectedCreatorRef = args.Value?.ToString() ?? string.Empty;
        if (!string.IsNullOrEmpty(_selectedCreatorRef))
        {
            _channelInput = _selectedCreatorRef;
        }
    }

    /// <summary>
    /// SUI-05: updates the browse-list creator filter. Empty string means "All creators".
    /// The predicate is folded into <see cref="GetVisibleChannelVideos"/> (T-62-03) so the
    /// filtered set automatically narrows Select-All and the harvested video set.
    /// </summary>
    private void OnBrowseCreatorFilterChanged(ChangeEventArgs args)
    {
        _browsCreatorFilter = args.Value?.ToString() ?? string.Empty;
    }

    /// <summary>
    /// Persists the current auto-approve on/off + cutoff (D-04/D-05/D-07). Called on toggle change
    /// and cutoff commit (blur), not per keystroke. The store clamps a bad cutoff before disk (T-59-03).
    /// </summary>
    private void SaveAutoApproveSettings()
    {
        AutoApproveCoordinator.Save(_autoApproveSettings);
    }

    /// <summary>
    /// Handles the auto-approve on/off toggle: updates the record (records are immutable) and persists.
    /// </summary>
    private void OnAutoApproveEnabledChanged(ChangeEventArgs args)
    {
        var enabled = args.Value is bool b && b;
        _autoApproveSettings = AutoApproveCoordinator.ApplyEnabledChange(_autoApproveSettings, enabled);
        SaveAutoApproveSettings();
    }

    /// <summary>
    /// Handles the cutoff commit (onchange/blur): parses the input, rebuilds the record, and persists.
    /// </summary>
    private void OnAutoApproveCutoffChanged(ChangeEventArgs args)
    {
        var updated = AutoApproveCoordinator.TryApplyCutoffChange(_autoApproveSettings, args.Value?.ToString());
        if (updated is not null)
        {
            _autoApproveSettings = updated;
            SaveAutoApproveSettings();
        }
    }

    private async Task RefreshCapDisplayAsync()
    {
        _monthlyCap = SpendCapCoordinator.GetMonthlyCapUsd();
        var monthKey = DateTime.UtcNow.ToString("yyyy-MM");
        _monthlySpent = await SpendCapCoordinator.GetMonthlyTotalAsync(monthKey);
    }

    /// <summary>
    /// Validates and applies a session cap override from the operator input (D-03).
    /// The new value is written to <see cref="SessionCapOverride.OverrideUsd"/>; the singleton
    /// ledger immediately reflects it (Pitfall 6 mitigated — same singleton seen by orchestrator).
    /// </summary>
    private async Task RaiseCapAsync()
    {
        if (!SpendCapCoordinator.TryRaiseCap(_capRaiseInput, out _))
        {
            // Why: V5 input validation — ignore invalid or negative input without throwing.
            return;
        }

        await RefreshCapDisplayAsync();
        StateHasChanged();
    }

    /// <summary>
    /// Stage A: runs a dry-run distill to project spend before any live execution.
    /// Passes <paramref name="redistillConfirmed"/> as the <c>redistill:</c> named argument so
    /// re-distill videos are counted in WouldRun only when the operator double-confirmed (HIGH-4).
    /// </summary>
    private async Task RunDistillStageAAsync(
        IReadOnlyList<string> distillIds,
        bool redistillConfirmed)
    {
        if (IsBusy)
        {
            return;
        }

        _distillDryRunInFlight = true;
        _distillLogLines.Clear();
        _distillDryRunResult = null;
        _distillLiveResult = null;
        _distillSpendConfirmed = false;
        _distillCancelled = false;
        _distillDryRunCts = new CancellationTokenSource();

        // Why: progress sink must marshal _distillLogLines.Add and StateHasChanged through
        // InvokeAsync — same disposal-safe pattern as harvest (T-45-18).
        var progress = new ActionOrchestratorProgress(msg =>
            InvokeAsync(() =>
            {
                try
                {
                    _distillLogLines.Add(msg);
                    StateHasChanged();
                }
                catch (ObjectDisposedException) { }
                catch (InvalidOperationException) { }
            }));

        try
        {
            // Why: Task.Run moves DistillAsync off the Blazor sync context (Pitfall 1).
            // redistill: is passed by name (HIGH-4) — value is the same gate as the dry-run button
            // enable condition, so re-distill videos enter distillIds and are counted in WouldRun
            // only when redistillConfirmed is true.
            _distillDryRunResult = await Task.Run(
                () => DistillOrchestrator.DistillAsync(
                    limit: distillIds.Count,
                    dryRun: true,
                    isSubscriptionProvider: DistillConfig.IsSubscriptionProvider,
                    redistill: redistillConfirmed,
                    videoIds: distillIds,
                    progress: progress,
                    cancellationToken: _distillDryRunCts.Token),
                _distillDryRunCts.Token);

            await RefreshCapDisplayAsync();
        }
        catch (OperationCanceledException)
        {
            _distillLogLines.Add("Distill cancelled.");
            _distillCancelled = true;
        }
        finally
        {
            _distillDryRunCts?.Dispose();
            _distillDryRunCts = null;
            _distillDryRunInFlight = false;
            await InvokeAsync(StateHasChanged);
        }
    }

    /// <summary>
    /// Stage B: runs the live distill after the operator has reviewed the dry-run and
    /// confirmed spend. Passes the same <paramref name="redistillConfirmed"/> gate so
    /// already-distilled videos are only re-processed when the double-confirm was given (HIGH-4).
    /// </summary>
    private async Task RunDistillStageBAsync(
        IReadOnlyList<string> distillIds,
        bool redistillConfirmed)
    {
        // Why: the reviewed-spend confirmation is a spend-safety gate (HARV-05). A subscription
        // ($0) provider has no metered spend, so the dry-run + confirm are skipped and Run Distill
        // is reachable directly; metered providers still require _distillSpendConfirmed.
        if (Runner.IsRunning || (!_distillSpendConfirmed && !DistillConfig.IsSubscriptionProvider))
        {
            return;
        }

        _distillLiveInFlight = true;
        _distillLogLines.Clear();
        _distillLiveResult = null;
        _distillCancelled = false;

        // Start elapsed clock and 1-second ticker for live progress display (260615-t7m).
        _distillStopwatch = Stopwatch.StartNew();
        _distillTotalElapsed = null;
        _distillTickerCts = new CancellationTokenSource();
        // Why: fire-and-forget ticker is display-only; PeriodicTimer + InvokeAsync keeps
        // re-renders on the Blazor sync context. OperationCanceledException and
        // ObjectDisposedException are swallowed so a circuit drop never throws from the ticker.
        _ = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
            try
            {
                while (await timer.WaitForNextTickAsync(_distillTickerCts.Token))
                {
                    await InvokeAsync(StateHasChanged);
                }
            }
            catch (OperationCanceledException) { }
            catch (ObjectDisposedException) { }
        });

        // Why: same disposal-safe progress pattern as Stage A and harvest (T-45-18).
        var progress = new ActionOrchestratorProgress(msg =>
            InvokeAsync(() =>
            {
                try
                {
                    // CurrentKind == LiveDistill routes this to the distill pane via OnRunnerChanged.
                    Runner.AppendLog(msg);
                }
                catch (ObjectDisposedException) { }
                catch (InvalidOperationException) { }
            }));

        try
        {
            await Runner.RunAsync<object?>(
                HarvestJobKind.LiveDistill,
                async ct =>
                {
                    // Why: dryRun: false executes the live distill. redistill: is the same gate as Stage A
                    // so the re-distill guard is consistent end-to-end (HIGH-4). Named argument form used
                    // to decouple from parameter position.
                    _distillLiveResult = await Task.Run(
                        () => DistillOrchestrator.DistillAsync(
                            limit: distillIds.Count,
                            dryRun: false,
                            isSubscriptionProvider: DistillConfig.IsSubscriptionProvider,
                            redistill: redistillConfirmed,
                            videoIds: distillIds,
                            progress: progress,
                            cancellationToken: ct),
                        ct);

                    // Refresh badges for distilled videos and update cap display.
                    if (_distillLiveResult.Success || _distillLiveResult.VideosDistilled > 0)
                    {
                        // Why: D-09 reuse — a completing SUBSCRIPTION distill via the manual fallback (D-12)
                        // auto-approves >=cutoff videos through the SAME shared step as the one-click path.
                        // Metered live distill never reaches here (Core refuses at line 244), so the shared
                        // step simply never runs for metered — metered auto-approve is DEFERRED.
                        _outcomeAutoApprovedCount = await AutoApproveCoordinator.ApplyAutoApproveAsync(_distillLiveResult, _autoApproveSettings, ct);

                        await RefreshBadgesAsync(distillIds);
                    }

                    await RefreshCapDisplayAsync();
                    return null;
                });
        }
        catch (OperationCanceledException)
        {
            _distillLogLines.Add("Distill cancelled.");
            _distillCancelled = true;
        }
        finally
        {
            // Stop elapsed clock and ticker before the final render so the result card shows
            // the frozen total time rather than a still-ticking value (260615-t7m).
            _distillStopwatch?.Stop();
            _distillTotalElapsed = _distillStopwatch?.Elapsed;
            _distillTickerCts?.Cancel();
            _distillTickerCts?.Dispose();
            _distillTickerCts = null;

            _distillLiveInFlight = false;
            if (_pendingLoaded)
            {
                await LoadPendingDistillAsync();
            }

            await InvokeAsync(StateHasChanged);
        }
    }

    private async Task RefreshCachedBrowseAsync(
        int eligibilityVersion, CancellationToken pageToken, HashSet<string>? skippedIds)
    {
        try
        {
            skippedIds ??= await LoadSkippedVideoIdsAsync(pageToken);
            await RefreshBadgesAsync(_channelVideos.Select(vm => vm.VideoId).ToArray(), pageToken);
            pageToken.ThrowIfCancellationRequested();
            _skippedVideoIds = skippedIds;
            SessionState.BrowseEligibilityVersion = eligibilityVersion;
        }
        catch (Exception)
        {
            // Why: store failures are non-fatal. Leave the version stale so the next visit can retry.
        }
    }

    private async Task RefreshBadgesAsync(IReadOnlyList<string> videoIds, CancellationToken cancellationToken = default)
    {
        List<VideoViewModel>? channelRows = null;
        Dictionary<string, VideoViewModel>? channelById = null;
        Dictionary<string, VideoViewModel>? queueById = null;
        var queueRowsVersion = _queueRowsVersion;

        foreach (var videoId in videoIds)
        {
            var newStatus = await StatusResolver.ResolveStatusAsync(videoId, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();

            // The UI can replace browse results or edit the queue while a status lookup awaits.
            if (channelById is null || !ReferenceEquals(channelRows, _channelVideos))
            {
                channelRows = _channelVideos;
                channelById = IndexBadgeRows(channelRows);
            }

            var channelVm = channelById.GetValueOrDefault(videoId);
            if (channelVm is not null)
            {
                channelVm.Status = newStatus;
            }

            if (queueById is null || queueRowsVersion != _queueRowsVersion || _disposed)
            {
                queueRowsVersion = _queueRowsVersion;
                queueById = IndexBadgeRows(_queueVideos);
            }

            var queueVm = queueById.GetValueOrDefault(videoId);
            if (queueVm is not null)
            {
                // Re-apply duplicate logic for queue items.
                queueVm.Status = (newStatus == VideoStatus.Harvested || newStatus == VideoStatus.Distilled)
                    ? VideoStatus.Duplicate
                    : newStatus;
            }
        }
    }

    private static Dictionary<string, VideoViewModel> IndexBadgeRows(List<VideoViewModel> rows)
    {
        var byId = new Dictionary<string, VideoViewModel>(rows.Count, StringComparer.Ordinal);
        foreach (var row in rows)
        {
            byId.TryAdd(row.VideoId, row);
        }

        return byId;
    }

    private async Task ConfirmBlockAsync(VideoViewModel vm)
    {
        if (IsBusy)
        {
            return;
        }

        _blockError = string.Empty;
        _pendingActionError = _pendingDistillVideos.Contains(vm);
        using var blockCts = new CancellationTokenSource();

        var progress = new ActionOrchestratorProgress(msg =>
            InvokeAsync(() =>
            {
                try
                {
                    _logLines.Add(msg);
                    StateHasChanged();
                }
                catch (ObjectDisposedException) { }
                catch (InvalidOperationException) { }
            }));

        try
        {
            // Why: Task.Run moves the destructive orchestrator call off the Blazor sync context.
            // BlockVideoAsync owns block-first/delete-second ordering — never call a store delete directly.
            var result = await Task.Run(
                () => CreatorCoordinator.BlockVideoAsync(vm.VideoId, progress, blockCts.Token),
                blockCts.Token);

            if (result.Success)
            {
                _blockError = string.Empty;
                _pendingActionError = false;
                RemovePendingVideo(vm.VideoId);
                // Re-resolve the badge so the row flips to Blocked.
                await RefreshBadgesAsync(new[] { vm.VideoId });
            }
            else
            {
                // Result-based failure (NO exception): surface operator-safe copy, do NOT refresh the badge.
                _blockError = !string.IsNullOrWhiteSpace(result.Message)
                    ? result.Message
                    : "Block failed — the video was not removed.";
                _logLines.Add(_blockError);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception)
        {
            // Why: do NOT echo exception.Message (may leak paths) — generic operator-safe copy only.
            _blockError = "Block failed — the video was not removed.";
            _logLines.Add(_blockError);
        }
        finally
        {
            // Clear the confirm state on EVERY outcome (success, result-false, throw).
            vm.PendingBlock = false;
            await InvokeAsync(StateHasChanged);
        }
    }

    // ── Elapsed formatting (260615-t7m) ─────────────────────────────────────
    private static string FormatElapsed(TimeSpan t) =>
        t.TotalSeconds < 60 ? $"{t.TotalSeconds:F0}s" : $"{(int)t.TotalMinutes}m {t.Seconds}s";

    // ── IDisposable: detach UI-only resources on circuit drop ───────────────
    /// <summary>
    /// Detaches page subscriptions and stops UI-only timers/cancellation sources owned by this
    /// component instance.
    /// </summary>
    public override void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Runner.Changed -= OnRunnerChanged;
        base.Dispose();
        _distillDryRunCts?.Cancel();
        _distillDryRunCts?.Dispose();
        // Why: ticker CTS must also be cancelled on disposal so the PeriodicTimer loop exits cleanly
        // when the operator closes the tab mid-distill (260615-t7m).
        _distillTickerCts?.Cancel();
        _distillTickerCts?.Dispose();
        _distillStopwatch?.Stop();
    }
}
