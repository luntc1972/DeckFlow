using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.Models.Agent;
using DeckFlow.Studio.Services.Agent;
using DeckFlow.Studio.ViewModels.Agent;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.Options;
using Microsoft.JSInterop;
using AgentRunSummary = DeckFlow.Studio.Models.Agent.AgentRunSummary;

namespace DeckFlow.Studio.Pages;

/// <summary>Displays the Studio Agent Workbench and its run library.</summary>
public sealed partial class AgentWorkbench
{
    [Inject]
    private IOptionsMonitor<AgentWorkbenchOptions> WorkbenchOptions { get; set; } = default!;

    private bool HasKeyFile => !string.IsNullOrWhiteSpace(WorkbenchOptions.CurrentValue.ApiKeyFile);

    private bool HasPrivateDir => !string.IsNullOrWhiteSpace(WorkbenchOptions.CurrentValue.AgentPrivateDir);

    private enum AgentView
    {
        Proposal,
        Chat,
        Activity,
        History,
        Comparison,
        Export
    }

    private static readonly AgentView[] DockViews =
        [AgentView.Proposal, AgentView.Chat, AgentView.Activity, AgentView.History, AgentView.Export];

    private IReadOnlyList<AgentRunSummary> _library = [];
    [Inject]
    private TimeProvider Clock { get; set; } = default!;

    private AgentWorkbenchSnapshot? _snapshot;
    private (AgentWorkbenchSnapshot Snapshot, AgentRunLimitState? State)? _firstRenderLimit;
    private AgentWorkbenchSnapshot? _deadlineSnapshot;
    private ITimer? _deadlineTimer;
    private DateTimeOffset? _durationNow;
    private bool _renderedDeadline;
    private static readonly TimeSpan FirstActionInterval = TimeSpan.FromSeconds(5);
    private const string FirstActionDetected = "The agent recorded its first action.";
    [Inject]
    private ILogger<AgentWorkbench> Logger { get; set; } = default!;

    private ITimer? _firstActionTimer;
    private int _firstActionVersion;
    private string? _firstActionStatus;
    private bool _launchInitiallyOpen = true;
    private AgentView _agentView;
    private string? _agentViewRunId;
    private bool _loading = true;
    private string? _operationMessage;
    private string? _requestedRunId;
    private int _loadVersion;
    private volatile bool _disposed;
    private AgentSetupResult? _setup;
    private RunCompletionSubscription? _runCompletion;

    internal Task CompletionRefresh { get; private set; } = Task.CompletedTask;

    private sealed class RunCompletionSubscription(string runId, CancellationToken token)
    {
        public string RunId { get; } = runId;
        public CancellationToken Token { get; } = token;
        public IDisposable? Registration { get; set; }
        public bool Busy { get; set; } = true;
        public bool Pending { get; set; }
    }
    private string? _historicalRevision;
    private AgentView _exportReturnView = AgentView.Chat;
    private AgentView _comparisonReturnView = AgentView.Chat;
    private string? _proposalId;
    private AgentView? _dockFocus;
    private readonly Dictionary<AgentView, ElementReference> _dockButtons = [];
    private AgentRevisionExport? _selectedExport;
    private int _selectionVersion;

    private bool IsAnalyze => _snapshot?.Run.Mode == AgentMode.Analyze;

    /// <summary>Gets or sets the run identifier supplied by the URL.</summary>
    [Parameter]
    [SupplyParameterFromQuery(Name = "run")]
    public string? RunId { get; set; }

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        base.OnInitialized();
        SetupCoordinator.Changed += OnSetupChanged;
        _setup = SetupCheck.Check();
    }

    /// <inheritdoc />
    protected override Task OnParametersSetAsync()
    {
        if (_setup is not { IsReady: true })
        {
            _loading = false;
            return Task.CompletedTask;
        }

        return LoadAsync();
    }

    private Task RecheckSetupAsync()
    {
        _setup = SetupCheck.Check();
        if (!_setup.IsReady)
        {
            return Task.CompletedTask;
        }

        _loadVersion = 0;
        return LoadAsync();
    }

    private async Task LoadAsync(bool force = false)
    {
        if (RunId is null && Session.LastRunId is { } lastRunId)
        {
            Navigation.NavigateTo($"agent-workbench?run={Uri.EscapeDataString(lastRunId)}", replace: true);
            return;
        }

        if (!force && _loadVersion > 0 && _requestedRunId == RunId)
        {
            return;
        }

        var runId = _requestedRunId = RunId;
        var version = ++_loadVersion;
        var cancellationToken = Cts.Token;
        _loading = true;
        StopFirstActionTimer();
        _firstActionStatus = null;
        _firstRenderLimit = null;
        _launchInitiallyOpen = true;
        StopDeadlineTimer();
        _snapshot = null;
        _operationMessage = null;
        _historicalRevision = null;

        var completion = SubscribeToRunCompletion(runId, cancellationToken);
        AgentWorkbenchSnapshot? snapshot;
        IReadOnlyList<AgentRunSummary> library;
        try
        {
            snapshot = string.IsNullOrEmpty(runId) ? null : await Coordinator.LoadAsync(runId, cancellationToken);
            library = snapshot is null ? await Coordinator.ListRunsAsync(cancellationToken) : [];
        }
        finally
        {
            if (completion is not null && _runCompletion == completion)
            {
                completion.Busy = false;
            }
        }

        if (version == _loadVersion && !cancellationToken.IsCancellationRequested && _requestedRunId == runId)
        {
            _historicalRevision = null;
            _selectedExport = null;
            if (snapshot is null && runId is not null && Session.LastRunId == runId)
            {
                Session.LastRunId = null;
            }

            _library = library;
            _loading = false;
            var update = SetLoadedSnapshotAsync(snapshot);
            if (!update.IsCompleted)
            {
                // Why: Yield to the parameter render for a synchronous load. An asynchronous load
                // needs an explicit render to show the snapshot while the first-action read is pending.
                await Task.Yield();
                if (!update.IsCompleted && version == _loadVersion && !_disposed
                    && _firstRenderLimit is { } initial && ReferenceEquals(initial.Snapshot, snapshot))
                {
                    StateHasChanged();
                }
            }

            await update;
            if (_disposed || version != _loadVersion)
            {
                return;
            }

            if (completion is not null)
            {
                if (completion.Pending)
                {
                    StateHasChanged();
                    CompletionRefresh = RefreshOnCompletionAsync(completion);
                    await CompletionRefresh;
                }
                else if (snapshot is null)
                {
                    DisposeRunCompletion();
                }
            }
        }
    }

    private RunCompletionSubscription? SubscribeToRunCompletion(string? runId, CancellationToken token)
    {
        DisposeRunCompletion();
        if (string.IsNullOrEmpty(runId))
        {
            return null;
        }

        var completion = new RunCompletionSubscription(runId, token);
        _runCompletion = completion;
        completion.Registration = Coordinator.SubscribeRunningCommandEnded(runId, () =>
        {
            _ = InvokeAsync(() =>
            {
                if (completion.Token.IsCancellationRequested || _runCompletion != completion)
                {
                    return Task.CompletedTask;
                }

                if (completion.Busy)
                {
                    completion.Pending = true;
                    return Task.CompletedTask;
                }

                CompletionRefresh = RefreshOnCompletionAsync(completion);
                return CompletionRefresh;
            });
        });
        return completion;
    }

    private async Task RefreshOnCompletionAsync(RunCompletionSubscription completion)
    {
        var version = _loadVersion;
        completion.Busy = true;
        try
        {
            do
            {
                completion.Pending = false;
                var snapshot = await Coordinator.LoadAsync(completion.RunId, completion.Token);
                if (version != _loadVersion || completion.Token.IsCancellationRequested ||
                    _requestedRunId != completion.RunId || _runCompletion != completion)
                {
                    return;
                }

                await SetLoadedSnapshotAsync(snapshot);
                if (_disposed || version != _loadVersion || _runCompletion != completion)
                {
                    return;
                }

                StateHasChanged();
            }
            while (completion.Pending);
        }
        finally
        {
            if (_runCompletion == completion)
            {
                completion.Busy = false;
            }
        }

        if (_snapshot is null)
        {
            if (Session.LastRunId == completion.RunId)
            {
                Session.LastRunId = null;
            }

            DisposeRunCompletion();
        }
    }

    private void DisposeRunCompletion()
    {
        var completion = _runCompletion;
        _runCompletion = null;
        completion?.Registration?.Dispose();
    }

    /// <inheritdoc />
    public override void Dispose()
    {
        _disposed = true;
        StopFirstActionTimer();
        StopDeadlineTimer();
        SetupCoordinator.Changed -= OnSetupChanged;
        DisposeRunCompletion();
        base.Dispose();
    }

    private async Task SetLoadedSnapshotAsync(AgentWorkbenchSnapshot? snapshot)
    {
        if (snapshot is not null && _agentViewRunId != snapshot.Run.RunId)
        {
            _agentViewRunId = snapshot.Run.RunId;
            _agentView = snapshot.StoppingReason is not null || snapshot.SelectedFinalRevisionId is not null
                ? AgentView.Export
                : snapshot.Proposals.Count > 0 ? AgentView.Proposal : AgentView.Chat;
            _exportReturnView = snapshot.Proposals.Count > 0 ? AgentView.Proposal : AgentView.Chat;
            _proposalId = null;
        }

        _snapshot = snapshot;
        if (snapshot is not null)
        {
            Session.LastRunId = snapshot.Run.RunId;
        }

        if (_firstActionTimer is not null)
        {
            StopFirstActionTimer();
        }

        await UpdateFirstActionAsync(snapshot);
    }

    private Task OpenLibrary()
    {
        StopFirstActionTimer();
        Session.SetupVisible = false;
        Session.LastRunId = null;
        if (RunId is not null)
        {
            Navigation.NavigateTo("agent-workbench");
            return Task.CompletedTask;
        }

        return LoadAsync(force: true);
    }

    private void ShowSetup()
    {
        StopFirstActionTimer();
        StopDeadlineTimer();
        Session.SetupVisible = true;
        Session.LastRunId = null;
        Session.Draft ??= (new AgentRunDraftState(), 1);
        if (RunId is not null)
        {
            Navigation.NavigateTo("agent-workbench");
        }
    }

    private void CancelSetup()
    {
        if (Session.Draft?.Fields is { } draft
            && (draft.IsDrafting || draft.InitializePhase == AgentRunInitializePhase.Initializing))
        {
            return;
        }

        Session.Draft = null;
        Session.SetupVisible = false;
        _operationMessage = null;
    }

    private void RememberWizardStep(AgentRunDraftState draft, int step)
    {
        if (Session.Draft?.Fields == draft)
        {
            Session.Draft = (draft, step);
        }
    }

    private void OnSetupChanged(Guid? createdRunId)
    {
        _ = InvokeAsync(() =>
        {
            if (_disposed)
            {
                return;
            }

            if (createdRunId is { } runId)
            {
                Navigation.NavigateTo($"agent-workbench?run={runId}");
            }
            else
            {
                StateHasChanged();
            }
        });
    }

    private async Task ShowResultAsync(Func<CancellationToken, Task<string>> operation)
    {
        if (_snapshot is not { } snapshot)
        {
            return;
        }

        var version = _loadVersion;
        var cancellationToken = Cts.Token;
        var pending = operation(cancellationToken);
        _snapshot = Coordinator.GetSnapshot(snapshot.Run.RunId) ?? snapshot;
        var message = await pending;
        if (version == _loadVersion && !cancellationToken.IsCancellationRequested)
        {
            _snapshot = Coordinator.GetSnapshot(snapshot.Run.RunId) ?? snapshot;
            _operationMessage = message;
            await UpdateFirstActionAsync(_snapshot);
        }
    }

    private static bool ShowLaunchBlock(AgentWorkbenchSnapshot? snapshot, AgentRunLimitState? limit) =>
        snapshot is { IsPreview: false, Run.RunState: AgentWorkbenchRunState.Active }
        && limit?.Kind is null or AgentRunLimitState.LimitKind.None;

    private async Task UpdateFirstActionAsync(AgentWorkbenchSnapshot? snapshot)
    {
        if (snapshot is null || !ShowLaunchBlock(snapshot, limit: null))
        {
            StopFirstActionTimer();
            return;
        }

        var limit = Coordinator.GetLimitState(snapshot);
        _firstRenderLimit = (snapshot, limit);
        if (!ShowLaunchBlock(snapshot, limit))
        {
            StopFirstActionTimer();
            return;
        }

        if (_firstActionTimer is null && _firstActionStatus != FirstActionDetected)
        {
            var version = ++_firstActionVersion;
            var action = await Task.Run(() => ReadFirstAction(snapshot.Run.RunId));
            if (_disposed || version != _firstActionVersion || !ReferenceEquals(_snapshot, snapshot)
                || !ShowLaunchBlock(snapshot, Coordinator.GetLimitState(snapshot)))
            {
                return;
            }

            await ApplyFirstActionAsync(snapshot, action, initial: _firstActionStatus is null);
        }
    }

    private bool? ReadFirstAction(string runId)
    {
        try
        {
            return Coordinator.ReadFirstAction(runId);
        }
        catch (Exception exception)
        {
            Logger.LogWarning("First-action read failed with {ExceptionType}.", exception.GetType().Name);
            return null;
        }
    }

    private async Task ApplyFirstActionAsync(AgentWorkbenchSnapshot snapshot, bool? action, bool initial)
    {
        var used = snapshot.Budget.Any(counter => counter.Used > 0);
        if (action == true)
        {
            _launchInitiallyOpen = !initial;
            _firstActionStatus = FirstActionDetected;
            StopFirstActionTimer();
            if (!used)
            {
                var version = _firstActionVersion;
                var token = Cts.Token;
                if (!initial)
                {
                    StateHasChanged();
                }

                var refreshed = await Coordinator.RefreshAfterFirstActionAsync(snapshot.Run.RunId, token);
                if (!_disposed && version == _firstActionVersion && ReferenceEquals(_snapshot, snapshot))
                {
                    _firstRenderLimit = null;
                    _snapshot = refreshed ?? snapshot;
                }
            }

            return;
        }

        _firstActionStatus = action is null
            ? "Studio could not read the run. It will try again."
            : "Waiting for the agent's first recorded action.";
        if (_firstActionTimer is null)
        {
            var version = _firstActionVersion;
            _firstActionTimer = Clock.CreateTimer(state => _ = PollFirstActionAsync(version), null,
                FirstActionInterval, Timeout.InfiniteTimeSpan);
        }
        else
        {
            _firstActionTimer.Change(FirstActionInterval, Timeout.InfiniteTimeSpan);
        }
    }

    private async Task PollFirstActionAsync(int version)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            await InvokeAsync(async () =>
            {
                if (_disposed || version != _firstActionVersion)
                {
                    return;
                }

                if (RenderedRun is not { } snapshot || !ShowLaunchBlock(snapshot, Coordinator.GetLimitState(snapshot)))
                {
                    StopFirstActionTimer();
                    return;
                }

                var runId = snapshot.Run.RunId;
                var action = await Task.Run(() => ReadFirstAction(runId));
                if (_disposed || version != _firstActionVersion || RenderedRun is not { } current
                    || current.Run.RunId != runId)
                {
                    return;
                }

                if (!ShowLaunchBlock(current, Coordinator.GetLimitState(current)))
                {
                    StopFirstActionTimer();
                    return;
                }

                var previous = _firstActionStatus;
                var poll = ApplyFirstActionAsync(current, action, initial: false);
                var currentVersion = _firstActionVersion;
                await poll;
                if (!_disposed && currentVersion == _firstActionVersion && previous != _firstActionStatus)
                {
                    StateHasChanged();
                }
            });
        }
        catch (ObjectDisposedException) when (_disposed)
        {
        }
        catch (OperationCanceledException) when (_disposed)
        {
        }
    }

    private void StopFirstActionTimer()
    {
        _firstActionVersion++;
        _firstActionTimer?.Dispose();
        _firstActionTimer = null;
    }

    private (bool Visible, bool Enabled) Availability(AgentWorkbenchSnapshot snapshot,
        AgentWorkbenchOperation operation, AgentRunLimitState? limit, string? revision = null) =>
        (Coordinator.IsVisible(snapshot, operation),
            Coordinator.IsEnabledForRender(snapshot, operation, limit, revision));

    private AgentRunLimitState? ReadRenderLimit(AgentWorkbenchSnapshot snapshot)
    {
        // Use the same limit decision for the initial check and the first render of that snapshot.
        var limit = _firstRenderLimit is { } initial && ReferenceEquals(initial.Snapshot, snapshot)
            ? initial.State : Coordinator.GetLimitState(snapshot);
        _firstRenderLimit = null;
        _renderedDeadline = limit?.Kind == AgentRunLimitState.LimitKind.Deadline;
        if (!ReferenceEquals(_deadlineSnapshot, snapshot))
        {
            // Sample for the first render and reuse that time when arming the timer.
            _durationNow = !_renderedDeadline && !snapshot.IsPreview
                && AgentBudgetText.GetLiveDurationDeadline(snapshot) is not null ? Clock.GetUtcNow() : null;
        }

        return limit;
    }

    private AgentWorkbenchSnapshot? RenderedRun => _setup is { IsReady: false } || _loading ? null : _snapshot;

    private void UpdateDeadlineTimer()
    {
        var snapshot = RenderedRun;
        if (_disposed || ReferenceEquals(_deadlineSnapshot, snapshot))
        {
            return;
        }

        StopDeadlineTimer();
        _deadlineSnapshot = snapshot;
        if (snapshot is null || snapshot.IsPreview || _renderedDeadline
            || snapshot.Run.RunState is AgentWorkbenchRunState.DeadlineExpired
            || snapshot.Run.Deadline is not { } deadline)
        {
            return;
        }

        var now = _durationNow ?? Clock.GetUtcNow();
        var delay = now < deadline ? GetDeadlineRefreshDelay(snapshot, deadline, now) : TimeSpan.Zero;
        var followHeader = _durationNow is not null && delay > TimeSpan.Zero;
        _deadlineTimer = Clock.CreateTimer(state => _ = RefreshDeadlineAsync(snapshot, deadline), null,
            ClampDeadlineDelay(delay, followHeader), Timeout.InfiniteTimeSpan);
    }

    private TimeSpan GetDeadlineRefreshDelay(AgentWorkbenchSnapshot snapshot, DateTimeOffset deadline, DateTimeOffset now)
    {
        var remaining = deadline - now;
        if (AgentBudgetText.GetLiveDurationDeadline(snapshot) is null)
        {
            return remaining;
        }

        return AgentRunClockText.GetRefreshDelay(deadline, snapshot.Run.RunState, now);
    }

    private static TimeSpan ClampDeadlineDelay(TimeSpan delay, bool allowSubMillisecond = false)
    {
        var minimumDelay = allowSubMillisecond ? TimeSpan.FromTicks(1) : TimeSpan.FromMilliseconds(1);
        var maximumDelay = TimeSpan.FromMilliseconds(uint.MaxValue - 1);
        return delay < minimumDelay ? minimumDelay : delay > maximumDelay ? maximumDelay : delay;
    }

    private async Task RefreshDeadlineAsync(AgentWorkbenchSnapshot snapshot, DateTimeOffset deadline)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            await InvokeAsync(() =>
            {
                if (!_disposed && ReferenceEquals(_deadlineSnapshot, snapshot) && ReferenceEquals(RenderedRun, snapshot))
                {
                    var now = Clock.GetUtcNow();
                    var previousDurationNow = _durationNow;
                    _durationNow = now;
                    if (now < deadline)
                    {
                        var liveDuration = AgentBudgetText.GetLiveDurationDeadline(snapshot) is not null;
                        // Match the header's backoff when an early callback leaves the minute count unchanged.
                        var minuteChanged = liveDuration && previousDurationNow is { } previous
                            && (deadline - previous).Ticks / TimeSpan.TicksPerMinute
                                != (deadline - now).Ticks / TimeSpan.TicksPerMinute;
                        _deadlineTimer?.Change(ClampDeadlineDelay(GetDeadlineRefreshDelay(snapshot, deadline, now), minuteChanged),
                            Timeout.InfiniteTimeSpan);
                        if (liveDuration)
                        {
                            StateHasChanged();
                        }

                        return;
                    }

                    if (_firstActionTimer is not null)
                    {
                        StopFirstActionTimer();
                    }

                    StopDeadlineTimer();
                    _deadlineSnapshot = snapshot;
                    StateHasChanged();
                }
            });
        }
        catch (ObjectDisposedException) when (_disposed)
        {
        }
    }

    private void StopDeadlineTimer()
    {
        _deadlineSnapshot = null;
        _deadlineTimer?.Dispose();
        _deadlineTimer = null;
    }

    private void CloseExport()
    {
        _agentView = _exportReturnView;
        _dockFocus = AgentView.Export;
    }

    private const string DeckGroupingStorageKey = "deckflow-studio-deck-group-mode";

    [Inject] private IJSRuntime DeckGroupingStorage { get; set; } = default!;

    private async Task RestoreDeckGroupingAsync(CancellationToken cancellationToken)
    {
        string? value = null;
        try
        {
            value = await DeckGroupingStorage.InvokeAsync<string?>(
                "sessionStorage.getItem", cancellationToken, DeckGroupingStorageKey);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception)
        {
            // Browser storage is optional. Use Type when it cannot be read.
        }

        if (_disposed || cancellationToken.IsCancellationRequested || Session.DeckGroupModeInitialized)
        {
            return;
        }

        Session.DeckGroupModeInitialized = true;
        var mode = AgentDeckGrouping.ParseMode(value);
        if (Session.DeckGroupMode != mode)
        {
            Session.DeckGroupMode = mode;
            StateHasChanged();
        }
    }

    private async Task SaveDeckGroupingAsync(string value)
    {
        var mode = AgentDeckGrouping.ParseMode(value);
        Session.DeckGroupMode = mode;
        Session.DeckGroupModeInitialized = true;
        try
        {
            await DeckGroupingStorage.InvokeVoidAsync(
                "sessionStorage.setItem", Cts.Token, DeckGroupingStorageKey, mode.ToString());
        }
        catch (Exception)
        {
            // Keep the choice for this circuit when browser storage is unavailable.
        }
    }

    /// <inheritdoc />
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        UpdateDeadlineTimer();
        if (_dockFocus is { } view)
        {
            _dockFocus = null;
            if (_snapshot is not null && _dockButtons.TryGetValue(view, out var button))
            {
                try
                {
                    await button.FocusAsync();
                }
                catch (JSDisconnectedException)
                {
                    // Why: The circuit may disconnect before focus can be restored.
                }
                catch (JSException)
                {
                    // Why: The browser may no longer be able to focus the button.
                }
                catch (InvalidOperationException)
                {
                    // Why: The renderer may no longer support interop.
                }
                catch (OperationCanceledException)
                {
                    // Why: Renderer shutdown may cancel the focus request.
                }
            }
        }

        if (firstRender && !_disposed && !Session.DeckGroupModeInitialized)
        {
            await RestoreDeckGroupingAsync(Cts.Token);
        }
    }

    private static string? RevisionLabel(AgentWorkbenchSnapshot snapshot, string? revisionId) =>
        snapshot.Revisions.FirstOrDefault(entry => entry.Id == revisionId)?.Label
        ?? (revisionId is not null && revisionId == snapshot.CurrentRevisionId ? snapshot.Run.CurrentRevisionLabel : null);

    private static string? ExportRevisionLabel(AgentWorkbenchSnapshot snapshot, AgentRevisionExport? revision)
    {
        var label = RevisionLabel(snapshot, revision?.RevisionId);
        return string.IsNullOrWhiteSpace(label) || Guid.TryParse(label, out _) ? null : label;
    }

    private AgentRevisionExport? ExportRevision(AgentWorkbenchSnapshot snapshot) =>
        _historicalRevision is null || _historicalRevision == snapshot.CurrentRevisionId
            ? AgentRevisionExport.FromSnapshot(snapshot) : _selectedExport;

    private async Task SelectRevisionAsync(string revision)
    {
        if (_snapshot is not { } snapshot)
        {
            return;
        }

        var version = _loadVersion;
        var selection = ++_selectionVersion;
        var token = Cts.Token;
        _historicalRevision = revision == snapshot.CurrentRevisionId ? null : revision;
        _selectedExport = null;
        if (_historicalRevision is not null)
        {
            var export = await Coordinator.LoadRevisionExportAsync(snapshot, revision, token);
            if (version == _loadVersion && selection == _selectionVersion && !token.IsCancellationRequested)
            {
                _selectedExport = export;
            }
        }
    }

    private Task CompareAsync(AgentWorkbenchSnapshot snapshot, string? revision)
    {
        _comparisonReturnView = _agentView;
        _agentView = AgentView.Comparison;
        return ShowResultAsync(token => Coordinator.CompareAsync(snapshot, revision, token));
    }

    private Task SendConversationMessageAsync(AgentWorkbenchSnapshot snapshot, string text, Action? confirmSent = null) =>
        ShowResultAsync(async _ =>
        {
            var result = await Coordinator.SendMessageAsync(snapshot, text);
            if (result.Outcome == AgentWorkbenchOutcome.Succeeded)
            {
                confirmSent?.Invoke();
            }

            return result.Message;
        });

    private Task RequestObservationsAsync(AgentWorkbenchSnapshot snapshot) =>
        Guid.TryParse(snapshot.Run.RunId, out var run) && Guid.TryParse(snapshot.CurrentRevisionId, out var revision)
            ? ShowResultAsync(token => Coordinator.ObserveAsync(new()
            {
                RunId = run,
                RevisionId = revision,
                Tool = AgentObservationTool.Analysis
            }, token))
            : Task.CompletedTask;

    private void SelectView(AgentView view)
    {
        if (view == AgentView.Export && _agentView != view)
        {
            _exportReturnView = _agentView;
        }

        _agentView = view;
    }

    private void BackFromComparison(bool returnToProposal)
    {
        _agentView = returnToProposal ? AgentView.Proposal : AgentView.Chat;
        _dockFocus = _agentView;
    }

    private int ProposalIndex(AgentWorkbenchSnapshot snapshot)
    {
        for (var index = 0; index < snapshot.Proposals.Count; index++)
        {
            if (snapshot.Proposals[index].PreviewId == _proposalId)
            {
                return index;
            }
        }

        return 0;
    }

    private const string WrongDecisionTarget = "This proposal is not the current decision target.";

    private async Task DecideAsync(AgentWorkbenchSnapshot snapshot, AgentWorkbenchProposal proposal,
        Func<CancellationToken, Task<string>> operation)
    {
        var version = _loadVersion;
        await ShowResultAsync(token => TargetsStoredProposal(snapshot, proposal)
            ? operation(token) : Task.FromResult(WrongDecisionTarget));

        // The keyed action panel is removed when its proposal is no longer shown.
        if (version == _loadVersion && _agentView == AgentView.Proposal && _snapshot is { } updated
            && SelectedProposal(updated)?.PreviewId != proposal.PreviewId)
        {
            _dockFocus = _agentView;
        }
    }

    private bool TargetsStoredProposal(AgentWorkbenchSnapshot snapshot, AgentWorkbenchProposal proposal) =>
        Coordinator.GetSnapshot(snapshot.Run.RunId)?.Proposals is [{ PreviewId: var targetId }]
        && targetId == proposal.PreviewId;

    private AgentWorkbenchProposal? SelectedProposal(AgentWorkbenchSnapshot snapshot) =>
        snapshot.Proposals.ElementAtOrDefault(ProposalIndex(snapshot));

    private void MoveProposal(AgentWorkbenchSnapshot snapshot, int offset) =>
        _proposalId = snapshot.Proposals.ElementAtOrDefault(ProposalIndex(snapshot) + offset)?.PreviewId;

    private static string DecklistDownload(string text) =>
        $"data:text/plain;charset=utf-8;base64,{Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(text))}";

    private static string StageLabel(AgentView view) => view == AgentView.Proposal ? "Proposal review" : view.ToString();

    private static string AriaBool(bool value) => value ? "true" : "false";
}
