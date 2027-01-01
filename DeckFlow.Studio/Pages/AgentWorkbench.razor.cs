using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.Models.Agent;
using DeckFlow.Studio.Services.Agent;
using DeckFlow.Studio.Shared.Agent;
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

    [Inject]
    private AgentRunFeedProducer FeedProducer { get; set; } = default!;

    [Inject]
    private IAgentRunFeed RunFeed { get; set; } = default!;

    private AgentRunFeedPoller? _feedPoller;
    private readonly AgentDecisionViewState _decisionView = new();
    private readonly string _visibilityWatchId = Guid.NewGuid().ToString("N");
    private DotNetObjectReference<AgentWorkbench>? _visibilityReference;
    private Task? _visibilityWatch;
    private long _feedGeneration;
    private bool _feedHandled;
    private bool _feedRenderPending;
    private Guid? _feedRunId;
    private Guid? _pendingFeedRunId;
    private AgentRunFeedCursor? _feedCursor;
    private readonly HashSet<string> _knownProposalIds = new(StringComparer.Ordinal);
    private readonly HashSet<string> _markedProposalIds = new(StringComparer.Ordinal);
    private int _newProposalCount;
    private ITimer? _firstActionTimer;
    private int _firstActionVersion;
    private string? _firstActionStatus;
    private bool _launchInitiallyOpen = true;
    private AgentView _agentView;
    private string? _agentViewRunId;
    private bool _loading = true;
    private string? _operationMessage;
    private AgentDecisionRefusal? _lastAnnouncedDecisionRefusal;
    private AgentDecisionRefusal? _activeRefusalAlert;
    private AgentDecisionRefusal? _announcedDecisionRefusal =>
        ReferenceEquals(_lastAnnouncedDecisionRefusal, _activeRefusalAlert) ? null : _lastAnnouncedDecisionRefusal;
    private (AgentWorkbenchProposal Proposal, AgentDecisionRefusal Refusal)? _reloadDecisionRefusal;
    private int _pendingOperations;
    private bool _renderedDecisionCommandRunning;
    private bool _reloadingStatus;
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
    private ElementReference _proposalListTarget;
    private bool _focusProposalList;
    private AgentView? _dockFocus;
    private bool _focusStoredDecision;
    private LastDecisionLine? _storedDecisionLine;
    private ElementReference _storedDecisionFallback;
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
        _feedPoller = new(FeedProducer, RunFeed, Clock, Logger,
            (generation, check, page) => HandleFeedUpdateAsync(generation, check, page, deferRender: true));
        SetupCoordinator.Changed += OnSetupChanged;
        Session.DraftPreparationChanged += OnDraftPreparationChanged;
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
        if (_disposed)
        {
            return;
        }

        if (!force && _loadVersion > 0 && _requestedRunId == RunId)
        {
            return;
        }

        StopFeedPoller();
        if (RunId is null && Session.LastRunId is { } lastRunId)
        {
            NavigateToRun(lastRunId, replace: true);
            return;
        }

        // Why: A newer load of the same run still owns the refusal announcement.
        if (_requestedRunId != RunId)
        {
            TakeReloadDecisionRefusal();
        }

        var runId = _requestedRunId = RunId;
        if (runId is not null)
        {
            _decisionView.EnterRun(runId);
        }
        else
        {
            _decisionView.LeaveRunView();
        }
        var version = ++_loadVersion;
        var cancellationToken = Cts.Token;
        _loading = true;
        _libraryWasVisible = false;
        StopFirstActionTimer();
        _firstActionStatus = null;
        _firstRenderLimit = null;
        _launchInitiallyOpen = true;
        StopDeadlineTimer();
        _snapshot = null;
        if (!_decisionView.HasAwaitedDecision)
        {
            _operationMessage = null;
        }

        _historicalRevision = null;

        var completion = SubscribeToRunCompletion(runId, cancellationToken);
        AgentWorkbenchSnapshot? snapshot;
        IReadOnlyList<AgentRunSummary> library;
        var endedDecision = _decisionView.EndedAwaitedCall;
        var proposalsRead = false;
        (AgentWorkbenchProposal? ClickedProposal, AgentDecisionRefusal Refusal)? deferredRefusal = null;
        try
        {
            if (runId is not null && _decisionView.HasAwaitedDecision)
            {
                proposalsRead = await Coordinator.ReloadStatusAsync(runId, cancellationToken);
                snapshot = Coordinator.GetSnapshot(runId);
            }
            else
            {
                snapshot = string.IsNullOrEmpty(runId) ? null : await Coordinator.LoadAsync(runId, cancellationToken);
            }
            library = snapshot is null ? await Coordinator.ListRunsAsync(cancellationToken) : [];
        }
        finally
        {
            // Why: Even a failed load must release its pending click. A superseded load no longer owns the slot.
            if (version == _loadVersion)
            {
                deferredRefusal = TakeReloadDecisionRefusal();
            }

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
            FinishAwaitedDecision(endedDecision, proposalsRead, snapshot);
            var update = SetLoadedSnapshotAsync(snapshot);
            // Why: Setting the snapshot can clear a refusal after a stored decision.
            if (!_disposed && deferredRefusal is { } deferred && RenderedRun is { } current
                && current.Run.RunId == runId && ReferenceEquals(current.DecisionRefusal, deferred.Refusal))
            {
                // Why: Opening another run discards the click while the refusal still needs announcing.
                if (deferred.ClickedProposal is { } clicked)
                {
                    _decisionView.KeepRefusedProposal(clicked);
                }

                _operationMessage = AnnounceRefusal(current, deferred.Refusal) ?? _operationMessage;
            }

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
        if (string.IsNullOrEmpty(runId))
        {
            DisposeRunCompletion();
            return null;
        }

        var previous = _runCompletion;
        var completion = new RunCompletionSubscription(runId, token);
        _runCompletion = completion;
        completion.Registration = Coordinator.SubscribeRunningCommandEnded(runId, call =>
        {
            _ = InvokeAsync(() =>
            {
                if (_runCompletion is not { } current || current.Token.IsCancellationRequested
                    || current.RunId != completion.RunId)
                {
                    return Task.CompletedTask;
                }

                var alreadyNoted = ReferenceEquals(_decisionView.EndedAwaitedCall, call);
                _decisionView.NoteEndedCall(call);
                // A notice queued by the old subscription can still end the same run's awaited decision.
                if (alreadyNoted || (current != completion && !ReferenceEquals(_decisionView.EndedAwaitedCall, call)))
                {
                    return Task.CompletedTask;
                }

                if (current.Busy)
                {
                    current.Pending = true;
                    return Task.CompletedTask;
                }

                CompletionRefresh = RefreshOnCompletionAsync(current);
                return CompletionRefresh;
            });
        });
        previous?.Registration?.Dispose();
        return completion;
    }

    private async Task RefreshOnCompletionAsync(RunCompletionSubscription completion)
    {
        var version = _loadVersion;
        completion.Busy = true;
        var decisionEnded = false;
        try
        {
            do
            {
                completion.Pending = false;
                var endedDecision = _decisionView.EndedAwaitedCall;
                var proposalsRead = false;
                AgentWorkbenchSnapshot? snapshot;
                if (endedDecision is not null)
                {
                    proposalsRead = await Coordinator.ReloadStatusAsync(completion.RunId, completion.Token);
                    snapshot = Coordinator.GetSnapshot(completion.RunId);
                }
                else
                {
                    snapshot = await Coordinator.LoadAsync(completion.RunId, completion.Token);
                }
                if (version != _loadVersion || completion.Token.IsCancellationRequested ||
                    _requestedRunId != completion.RunId || _runCompletion != completion)
                {
                    return;
                }

                var previous = _snapshot;
                var selected = previous is null ? null : SelectedProposal(previous);
                var finishedDecision = FinishAwaitedDecision(endedDecision, proposalsRead, snapshot);
                decisionEnded |= finishedDecision;
                await SetLoadedSnapshotAsync(snapshot);
                if (_disposed || version != _loadVersion || _runCompletion != completion)
                {
                    return;
                }

                if (finishedDecision && previous is not null && selected is not null)
                {
                    FocusAfterDecision(previous, selected);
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

        if (decisionEnded && _runCompletion == completion && _feedPoller is not null)
        {
            await RefreshFeedAsync();
        }

        if (_snapshot is null && _runCompletion == completion)
        {
            StopFeedPoller();
            if (Session.LastRunId == completion.RunId)
            {
                Session.LastRunId = null;
            }

            DisposeRunCompletion();
        }
    }

    private bool FinishAwaitedDecision(AgentCliInFlightCall? call, bool proposalsRead, AgentWorkbenchSnapshot? snapshot)
    {
        if (call is null || !ReferenceEquals(call, _decisionView.EndedAwaitedCall))
        {
            return false;
        }

        var end = _decisionView.EndAwaitedDecision(call, proposalsRead, snapshot?.Proposals);
        _operationMessage = AgentDecisionViewState.GetSentence(end);
        if (end == AgentDecisionViewState.DecisionEnd.Stored)
        {
            FocusStoredDecision();
        }
        return true;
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
        TakeReloadDecisionRefusal();
        _feedPoller?.Dispose();
        StopFeedPoller();
        StopFirstActionTimer();
        StopDeadlineTimer();
        SetupCoordinator.Changed -= OnSetupChanged;
        Session.DraftPreparationChanged -= OnDraftPreparationChanged;
        DisposeRunCompletion();
        if (_visibilityReference is { } reference)
        {
            _visibilityReference = null;
            _ = UnwatchVisibilityAsync(reference);
        }

        base.Dispose();
    }

    private (AgentWorkbenchProposal? ClickedProposal, AgentDecisionRefusal Refusal)? TakeReloadDecisionRefusal()
    {
        var deferred = _reloadDecisionRefusal;
        _reloadDecisionRefusal = null;
        // Why: Only the click that still owns the pending slot can supply the refused card.
        if (deferred is { } pending && _decisionView.IsPendingProposal(pending.Proposal))
        {
            _decisionView.ClearPendingProposal(pending.Proposal);
            return pending;
        }

        // Why: The refusal still belongs to this load when its click has been discarded.
        return deferred is { } announcement ? (null, announcement.Refusal) : null;
    }

    private async Task SetLoadedSnapshotAsync(AgentWorkbenchSnapshot? snapshot)
    {
        if (snapshot is not null && _agentViewRunId != snapshot.Run.RunId)
        {
            if (_agentViewRunId is { } previousRunId)
            {
                Coordinator.ClearDecisionRefusal(previousRunId);
            }

            _lastAnnouncedDecisionRefusal = null;
            _agentViewRunId = snapshot.Run.RunId;
            var hasRound = snapshot.DecisionRefusal is not null || snapshot.Proposals?.Any(proposal => proposal is { IsInRound: true }) == true;
            _agentView = snapshot.StoppingReason is not null || snapshot.SelectedFinalRevisionId is not null
                ? AgentView.Export
                : hasRound ? AgentView.Proposal : AgentView.Chat;
            _exportReturnView = hasRound ? AgentView.Proposal : AgentView.Chat;
            _proposalId = null;
            _knownProposalIds.Clear();
            _markedProposalIds.Clear();
            _newProposalCount = 0;
        }

        SetSnapshot(snapshot);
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

    private async Task OpenLibrary()
    {
        StopFeedPoller();
        StopFirstActionTimer();
        Session.SetupVisible = false;
        Session.LastRunId = null;
        if (RunId is not null)
        {
            Navigation.NavigateTo("agent-workbench");
            return;
        }

        await LoadAsync(force: true);
    }

    private void ShowSetup() => OpenSetup(continueExisting: false);

    private void ReopenDraft()
    {
        if (!_disposed && !_changingDraft && !DraftInitializing && Session.Draft is not null)
        {
            Session.SetupVisible = true;
            _focusWizardHeading = true;
        }
    }

    private void ShowSetupFromBanner() => OpenSetup(continueExisting: true);

    private void OpenSetup(bool continueExisting)
    {
        if (_disposed || _changingDraft || DraftInitializing || (!continueExisting && UnsavedDraftPending) || (Session.SetupVisible && RunId is null))
        {
            return;
        }

        if (Session.Draft is { } draft && (Session.SetupVisible || continueExisting || draft.Fields.InitializePhase is AgentRunInitializePhase.Unknown or AgentRunInitializePhase.Failed))
        {
            StopFeedPoller();
            StopFirstActionTimer();
            StopDeadlineTimer();
            Session.LastRunId = null;
            Session.SetupVisible = true;
        }
        else
        {
            OpenWizard(Guid.NewGuid(), new AgentRunDraftState(), 1, default, allowMissing: true);
        }
        if (RunId is not null)
        {
            Navigation.NavigateTo("agent-workbench");
        }
    }

    private void OpenWizard(Guid id, AgentRunDraftState fields, int step, (long Counter, Guid Writer) revision,
        bool allowMissing)
    {
        StopFeedPoller();
        StopFirstActionTimer();
        StopDeadlineTimer();
        Session.LastRunId = null;
        Session.DraftId = id;
        Session.WizardId = Guid.NewGuid();
        SetWizardDraft(fields, step, revision, allowMissing);
        Session.SetupVisible = true;
        _operationMessage = null;
        _libraryDraftNotice = null;
    }

    private void SetWizardDraft(AgentRunDraftState fields, int step, (long Counter, Guid Writer) revision,
        bool allowMissing)
    {
        Session.Draft = (fields, step);
        Session.DraftRevision = revision;
        Session.DraftNeverSaved = allowMissing;
        Session.AllowMissingDraft = false;
        Session.DraftClearedForInitialize = false;
        Session.DraftChangedElsewhere = false;
        Session.DraftRemovedElsewhere = false;
        _draftRestoreNotice = allowMissing ? null : "Your saved draft was restored.";
        Session.DraftSaveFailed = false;
        _draftSaveFailed = false;
    }

    private Task ResumeDraft(Guid id) => ChangeDraftAsync(async () =>
    {
        if (Session.SetupVisible || DraftInitializing)
        {
            return;
        }

        if (id == Session.DraftId && Session.Draft is not null)
        {
            var saved = await DraftStorage.LoadAsync(id, Cts.Token);
            if (_disposed)
            {
                return;
            }

            if (saved is not null && (saved.SaveCounter, saved.SavingSessionId) != Session.DraftRevision)
            {
                Session.DraftRemovedElsewhere = false;
                Session.DraftChangedElsewhere = true;
            }

            Session.SetupVisible = true;
            _libraryDraftNotice = null;
            _focusWizardHeading = true;
            return;
        }

        if (UnknownDraftPending || UnsavedDraftPending)
        {
            return;
        }

        var draft = await DraftStorage.LoadAsync(id, Cts.Token, reportReadFailure: true);
        if (_disposed || Session.SetupVisible || DraftInitializing || UnknownDraftPending || UnsavedDraftPending)
        {
            return;
        }

        if (draft is null)
        {
            RemoveSavedDraft(id);
            return;
        }

        OpenWizard(draft.Id, draft.Fields, draft.Step, (draft.SaveCounter, draft.SavingSessionId),
            allowMissing: false);
        _focusWizardHeading = true;
    });

    private Task CancelSetup()
    {
        if (Session.Draft?.Fields is { } draft
            && (draft.IsDrafting || draft.InitializePhase == AgentRunInitializePhase.Initializing))
        {
            return Task.CompletedTask;
        }

        return Session.DraftId == Guid.Empty
            || (Session.DraftSaveFailed && (Session.DraftNeverSaved || Session.DraftClearedForInitialize))
            ? ChangeDraftAsync(CloseDraftAsync)
            : DiscardDraftAsync(Session.DraftId);
    }

    private Task DiscardDraftAsync(Guid id) => ChangeDraftAsync(async () =>
    {
        if (id == Session.DraftId && DraftInitializing)
        {
            return;
        }

        var index = _savedDrafts.Rows.ToList().FindIndex(row => row.Id == id);
        try
        {
            await DraftStorage.ClearAsync(id, Cts.Token);
            if (!_disposed)
            {
                RemoveSavedDraft(id);
                if (_libraryDraftNotice == DiscardDraftFailure)
                {
                    _libraryDraftNotice = null;
                }
                if (_operationMessage == DiscardDraftFailure)
                {
                    _operationMessage = null;
                }
                _libraryWasVisible = false;
                if (id == Session.DraftId)
                {
                    await CloseDraftAsync();
                }

                _discardFocusIndex = Math.Max(0, index);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Logger.LogWarning("Could not clear wizard draft ({ExceptionType}).", exception.GetType().Name);
            _libraryDraftNotice = _operationMessage = DiscardDraftFailure;
        }
    });

    private Task CloseDraftAsync()
    {
        if (DraftInitializing)
        {
            return Task.CompletedTask;
        }

        Session.Draft = null;
        Session.DraftSaveFailed = false;
        Session.DraftNeverSaved = false;
        Session.AllowMissingDraft = false;
        Session.DraftClearedForInitialize = false;
        Session.SetupVisible = false;
        _operationMessage = null;
        _draftRestoreNotice = null;
        _libraryDraftNotice = null;
        _libraryWasVisible = false;
        return Task.CompletedTask;
    }

    private async Task ChangeDraftAsync(Func<Task> change)
    {
        if (_disposed || _changingDraft)
        {
            return;
        }

        _changingDraft = true;
        await _draftFileOperation.WaitAsync();
        try
        {
            if (!_disposed)
            {
                await change();
            }
        }
        catch (OperationCanceledException) when (_disposed)
        {
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Logger.LogWarning("Could not open wizard draft ({ExceptionType}).", exception.GetType().Name);
            _libraryDraftNotice = "The saved draft could not be opened. Try again.";
        }
        finally
        {
            _changingDraft = false;
            _draftFileOperation.Release();
        }
    }

    private async Task RememberWizardStep(AgentRunDraftState draft, int step)
    {
        if (!_disposed && !DraftInitializing && Session.Draft?.Fields == draft)
        {
            Session.Draft = (draft, step);
            _draftRestoreNotice = null;
            await SaveWizardDraftAsync();
        }
    }

    [Inject] private AgentRunDraftStorage DraftStorage { get; set; } = default!;
    private readonly SemaphoreSlim _draftFileOperation = new(1);
    private (IReadOnlyList<AgentRunDraftSummary> Rows, int OlderCount) _savedDrafts = ([], 0);
    private int _draftLoadVersion;
    private string? _draftRestoreNotice;
    private string? _libraryDraftNotice;
    private bool _libraryWasVisible;
    private bool _focusWizardHeading;
    private int? _discardFocusIndex;
    private DeckFlow.Studio.Shared.Agent.RunLibrary? _runLibrary;
    private DeckFlow.Studio.Shared.Agent.RunSetupWizard? _runSetupWizard;
    private bool DraftInitializing => Session.Draft?.Fields.InitializePhase == AgentRunInitializePhase.Initializing;
    private bool UnknownDraftPending => Session.Draft?.Fields.InitializePhase == AgentRunInitializePhase.Unknown;
    private const string DiscardDraftFailure = "The saved draft could not be discarded. Try again.";
    private bool UnsavedDraftPending => !UnknownDraftPending && Session.Draft is { } draft
        && (Session.DraftRemovedElsewhere || Session.DraftChangedElsewhere || Session.AllowMissingDraft || Session.DraftSaveFailed
            || (Session.DraftClearedForInitialize && draft.Fields.InitializePhase == AgentRunInitializePhase.Failed));
    private bool _draftSaveFailed;
    private bool _changingDraft;

    private Task SaveWizardDraftAsync() => SaveWizardDraftAsync(overwrite: false);

    private async Task SaveCompletedImportAsync(AgentRunDraftState draft)
    {
        await SaveWizardDraftAsync(overwrite: false, edited: true, completedImport: draft);
        if (!_disposed)
        {
            await InvokeAsync(StateHasChanged);
        }
    }

    private async Task SaveWizardDraftAsync(bool overwrite, bool recoverInitialize = false, bool edited = false,
        AgentRunDraftState? completedImport = null)
    {
        // A save requested by a live page can finish after that page leaves the workbench.
        var fields = Session.Draft?.Fields;
        if (completedImport is null && !recoverInitialize && (_disposed || !Session.SetupVisible || DraftInitializing))
        {
            return;
        }

        await _draftFileOperation.WaitAsync();
        try
        {
            if (Session.Draft is not { } draft || draft.Fields != fields
                || (completedImport is not null && completedImport != draft.Fields)
                || (recoverInitialize && draft.Fields.InitializePhase != AgentRunInitializePhase.Failed)
                || Session.DraftRemovedElsewhere || (Session.DraftChangedElsewhere && !overwrite)
                || draft.Fields.InitializePhase == AgentRunInitializePhase.Initializing
                || (draft.Fields.InitializePhase == AgentRunInitializePhase.Unknown
                    && (!draft.Fields.LibraryChecked || (Session.DraftClearedForInitialize && !edited && !overwrite))))
            {
                return;
            }

            if (Session.DraftId == Guid.Empty)
            {
                Session.DraftId = Guid.NewGuid();
            }

            var allowMissing = !overwrite && Session.DraftMayBeMissing;
            var result = await DraftStorage.SaveAsync(Session.DraftId, Session.WizardId, Session.DraftRevision,
                allowMissing, overwrite, draft.Fields, draft.Step, CancellationToken.None);
            Session.DraftRemovedElsewhere = result.Removed;
            Session.DraftChangedElsewhere = result.Changed;
            Session.DraftClearedForInitialize = false;
            if (!result.Removed && !result.Changed)
            {
                Session.AllowMissingDraft = false;
                Session.DraftNeverSaved = false;
                Session.DraftRevision = (result.Counter, Session.WizardId);
                Session.DraftSaveFailed = false;
                _draftSaveFailed = false;
            }
        }
        catch (OperationCanceledException) when (_disposed)
        {
        }
        catch (Exception exception)
        {
            Session.DraftSaveFailed = true;
            if (!_draftSaveFailed)
            {
                _draftSaveFailed = true;
                Logger.LogWarning("Could not save wizard draft ({ExceptionType}).", exception.GetType().Name);
            }
        }
        finally
        {
            _draftFileOperation.Release();
        }
    }

    private Task LoadOtherVersionAsync() => ChangeDraftAsync(async () =>
    {
        if (DraftInitializing || UnknownDraftPending)
        {
            return;
        }

        Session.AllowMissingDraft = false;
        if (await DraftStorage.LoadAsync(Session.DraftId, Cts.Token) is { } other && !_disposed
            && !DraftInitializing && !UnknownDraftPending)
        {
            SetWizardDraft(other.Fields, other.Step, (other.SaveCounter, other.SavingSessionId), allowMissing: false);
            Session.WizardId = Guid.NewGuid();
            _focusWizardHeading = true;
        }
        else if (!_disposed && !DraftInitializing && !UnknownDraftPending)
        {
            Session.DraftChangedElsewhere = false;
            Session.DraftRemovedElsewhere = true;
            Session.DraftClearedForInitialize = false;
        }
    });

    private Task KeepMineAsync() => SaveWizardDraftAsync(overwrite: true);

    private Task KeepWorking()
    {
        Session.AllowMissingDraft = true;
        Session.DraftRemovedElsewhere = false;
        _focusWizardHeading = true;
        return SaveWizardDraftAsync();
    }

    private bool LibraryVisible => !_disposed && !_loading && _setup is { IsReady: true }
        && RenderedRun is null && !Session.SetupVisible;

    private void RemoveSavedDraft(Guid id) =>
        _savedDrafts = (_savedDrafts.Rows.Where(row => row.Id != id).ToArray(), _savedDrafts.OlderCount);

    private async Task LoadSavedDraftAsync()
    {
        if (_disposed)
        {
            return;
        }

        var token = Cts.Token;
        var version = ++_draftLoadVersion;
        try
        {
            var drafts = await DraftStorage.ListAsync(token);
            if (version == _draftLoadVersion && _libraryWasVisible && LibraryVisible
                && (drafts.SkippedUnreadable || drafts.OlderCount != _savedDrafts.OlderCount
                    || !drafts.Rows.SequenceEqual(_savedDrafts.Rows)))
            {
                _savedDrafts = (drafts.Rows, drafts.OlderCount);
                StateHasChanged();
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            Logger.LogWarning("Could not list wizard drafts ({ExceptionType}).", exception.GetType().Name);
        }
    }

    private async Task InitializeWizardAsync(AgentInitializeRunRequest? request)
    {
        if (request is null || _disposed || _changingDraft || !SetupCoordinator.MayInitialize
            || Session.Draft?.Fields is not { } draft
            || Session.DraftRemovedElsewhere || Session.DraftChangedElsewhere)
        {
            return;
        }

        var previousPhase = draft.InitializePhase;
        draft.InitializePhase = AgentRunInitializePhase.Initializing;
        Session.NotifyDraftPreparationChanged();
        Task? initialization = null;
        try
        {
            await ChangeDraftAsync(InitializeAfterClearingDraftAsync);
        }
        finally
        {
            if (initialization is null)
            {
                draft.InitializePhase = previousPhase;
                Session.NotifyDraftPreparationChanged();
            }
        }

        if (initialization is not null)
        {
            await initialization;
            if (Session.Draft is null)
            {
                Session.DraftId = Guid.Empty;
                Session.DraftNeverSaved = false;
                Session.DraftClearedForInitialize = false;
            }

            if (Session.Draft?.Fields == draft && draft.InitializePhase == AgentRunInitializePhase.Failed)
            {
                await SaveWizardDraftAsync(overwrite: false, recoverInitialize: true);
                Session.NotifyDraftPreparationChanged();
            }
        }

        async Task InitializeAfterClearingDraftAsync()
        {
            if (Session.DraftRemovedElsewhere || Session.DraftChangedElsewhere)
            {
                return;
            }

            // An explicitly confirmed retry can still own a draft whose file this session removed.
            var allowMissing = Session.DraftMayBeMissing;
            Session.AllowMissingDraft = false;
            try
            {
                if (Session.DraftId != Guid.Empty)
                {
                    var conflict = await DraftStorage.ClearForInitializeAsync(Session.DraftId, Session.DraftRevision,
                        allowMissing, Cts.Token);
                    Session.DraftRemovedElsewhere = conflict.Removed;
                    Session.DraftChangedElsewhere = conflict.Changed;
                    if (conflict.Removed || conflict.Changed)
                    {
                        Session.DraftClearedForInitialize = false;
                        return;
                    }
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                or System.Text.Json.JsonException or InvalidDataException)
            {
                Logger.LogWarning("Could not clear wizard draft ({ExceptionType}).", exception.GetType().Name);
                _operationMessage = "The saved draft could not be cleared, so the run was not started. Try again.";
                return;
            }

            Session.DraftClearedForInitialize = true;
            _operationMessage = null;
            draft.InitializePhase = previousPhase;
            initialization = SetupCoordinator.InitializeAsync(request);
        }
    }

    private void OnDraftPreparationChanged()
    {
        _ = InvokeAsync(async () =>
        {
            if (_disposed)
            {
                return;
            }

            StateHasChanged();
            if (LibraryVisible && Session.Draft?.Fields.InitializePhase == AgentRunInitializePhase.Failed)
            {
                await LoadSavedDraftAsync();
            }
        });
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
                _draftRestoreNotice = null;
                NavigateToRun(runId.ToString());
            }
            else
            {
                StateHasChanged();
            }
        });
    }

    private void NavigateToRun(string runId, bool replace = false)
    {
        var destination = $"agent-workbench?run={Uri.EscapeDataString(runId)}";
        if (Navigation.Uri != Navigation.ToAbsoluteUri(destination).AbsoluteUri)
        {
            Navigation.NavigateTo(destination, replace: replace);
        }
    }

    private Task ShowResultAsync(Func<CancellationToken, Task<string>> operation) =>
        ShowResultCoreAsync(operation, onResult: null);

    private async Task ShowResultCoreAsync(Func<CancellationToken, Task<string>> operation, Action<string?>? onResult)
    {
        if (_snapshot is not { } snapshot)
        {
            return;
        }

        var version = _loadVersion;
        var generation = _feedGeneration;
        var cancellationToken = Cts.Token;
        _pendingOperations++;
        try
        {
            var pending = operation(cancellationToken);
            SetSnapshot(Coordinator.GetSnapshot(snapshot.Run.RunId) ?? snapshot);
            var message = await pending;
            if (generation == _feedGeneration && version == _loadVersion && !cancellationToken.IsCancellationRequested)
            {
                SetSnapshot(Coordinator.GetSnapshot(snapshot.Run.RunId) ?? snapshot);
                var previousMessage = _operationMessage;
                _operationMessage = message;
                onResult?.Invoke(previousMessage);
                await UpdateFirstActionAsync(_snapshot);
            }
        }
        finally
        {
            if (generation == _feedGeneration)
            {
                _pendingOperations--;
            }
        }
    }

    private bool ShowRunChangedNotice(AgentWorkbenchSnapshot snapshot) =>
        _pendingOperations == 0 && _runCompletion?.Busy != true
        && Coordinator.GetRunningCommands(snapshot.Run.RunId).Count == 0
        && Coordinator.IsStatusOlder(snapshot);

    private async Task ReloadRunStatusAsync()
    {
        if (_reloadingStatus || _snapshot is not { } snapshot || !ShowRunChangedNotice(snapshot))
        {
            return;
        }

        var generation = _feedGeneration;
        var token = Cts.Token;
        _reloadingStatus = true;
        try
        {
            var endedDecision = _decisionView.EndedAwaitedCall;
            var proposalsRead = await Coordinator.ReloadStatusAsync(snapshot.Run.RunId, token);
            if (generation == _feedGeneration && !_disposed && !token.IsCancellationRequested
                && Coordinator.GetSnapshot(snapshot.Run.RunId) is { } updated)
            {
                FinishAwaitedDecision(endedDecision, proposalsRead, updated);
                SetSnapshot(updated);
            }
        }
        finally
        {
            if (generation == _feedGeneration)
            {
                _reloadingStatus = false;
            }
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
            // Why: A feed update can replace the snapshot without superseding this first-action read.
            if (_disposed || version != _firstActionVersion || _snapshot is not { } current
                || current.Run.RunId != snapshot.Run.RunId || !ShowLaunchBlock(current, Coordinator.GetLimitState(current)))
            {
                return;
            }

            await ApplyFirstActionAsync(current, action, initial: _firstActionStatus is null);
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

                var runId = snapshot.Run.RunId;
                await Coordinator.RefreshAfterFirstActionAsync(runId, token);
                if (!_disposed && version == _firstActionVersion && _snapshot is { } current && current.Run.RunId == runId)
                {
                    _firstRenderLimit = null;
                    // Why: The feed can publish a newer snapshot before the status refresh resumes.
                    SetSnapshot(Coordinator.GetSnapshot(runId) ?? current);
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
        SelectView(_exportReturnView);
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

    private static async Task RestoreFocusAsync(ElementReference element)
    {
        try
        {
            await element.FocusAsync();
        }
        catch (JSDisconnectedException)
        {
            // The browser may disconnect before focus can be restored.
        }
        catch (Exception exception) when (exception is JSException or InvalidOperationException or OperationCanceledException)
        {
            // The renderer or browser may disconnect before focus can be restored.
        }
    }

    /// <summary>Updates the run feed cadence when the browser tab changes visibility.</summary>
    [JSInvokable]
    public void OnTabVisibilityChanged(bool hidden) => _feedPoller?.SetHidden(hidden);

    private async Task WatchVisibilityAsync(DotNetObjectReference<AgentWorkbench> reference)
    {
        try
        {
            await DeckGroupingStorage.InvokeVoidAsync("studioVisibility.watch", _visibilityWatchId, reference);
        }
        catch (Exception)
        {
            // Browser visibility reporting is optional.
        }
    }

    private async Task UnwatchVisibilityAsync(DotNetObjectReference<AgentWorkbench> reference)
    {
        try
        {
            if (_visibilityWatch is { } watch)
            {
                await watch;
            }

            await DeckGroupingStorage.InvokeVoidAsync("studioVisibility.unwatch", _visibilityWatchId);
        }
        catch (Exception)
        {
            // The renderer or browser may disconnect during teardown.
        }
        finally
        {
            reference.Dispose();
        }
    }

    /// <inheritdoc />
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        var visibleRefusal = RenderedRun is { } snapshot ? VisibleDecisionRefusal(snapshot) : null;
        // Why: Keep the live region on the same banner across renders and clear it when the banner leaves the view.
        if (ReferenceEquals(visibleRefusal, _activeRefusalAlert) is false)
        {
            _activeRefusalAlert = ReferenceEquals(visibleRefusal, _lastAnnouncedDecisionRefusal) ? null : visibleRefusal;
        }

        if (visibleRefusal is { } refusal)
        {
            _lastAnnouncedDecisionRefusal = refusal;
            if (_operationMessage == refusal.Message)
            {
                _operationMessage = null;
            }
        }

        if (firstRender && !_disposed)
        {
            _visibilityReference = DotNetObjectReference.Create(this);
            _visibilityWatch = WatchVisibilityAsync(_visibilityReference);
        }

        var libraryVisible = LibraryVisible;
        var libraryOpened = libraryVisible && !_libraryWasVisible;
        _libraryWasVisible = libraryVisible;
        var draftLoad = libraryOpened ? LoadSavedDraftAsync() : Task.CompletedTask;
        var feedStart = StartFeedFromStorageAsync();

        UpdateDeadlineTimer();
        if (!_disposed && _focusWizardHeading && Session.SetupVisible && _runSetupWizard is { } wizard)
        {
            _focusWizardHeading = false;
            await RestoreFocusAsync(wizard.Heading);
        }

        if (!_disposed && _discardFocusIndex is { } index && !Session.SetupVisible && RenderedRun is null
            && _runLibrary is { } library)
        {
            _discardFocusIndex = null;
            await RestoreFocusAsync(library.DraftFocusTarget(index));
        }

        if (!_disposed && _focusProposalList)
        {
            _focusProposalList = false;
            await RestoreFocusAsync(_proposalListTarget);
        }

        if (_focusStoredDecision)
        {
            _focusStoredDecision = false;
            if (_agentView == AgentView.Proposal && _decisionView.StoredPreviewId is not null && _snapshot is { } currentSnapshot)
            {
                await RestoreFocusAsync(GetStoredDecision(currentSnapshot) is not null && _storedDecisionLine is { } line
                    ? line.Element : _storedDecisionFallback);
            }
        }

        if (_dockFocus is { } view)
        {
            _dockFocus = null;
            if (_snapshot is not null && _dockButtons.TryGetValue(view, out var button))
            {
                await RestoreFocusAsync(button);
            }
        }

        if (firstRender && !_disposed && !Session.DeckGroupModeInitialized)
        {
            await RestoreDeckGroupingAsync(Cts.Token);
        }

        await draftLoad;
        await feedStart;
        if (firstRender && _visibilityWatch is { } watch)
        {
            await watch;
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
        SelectView(AgentView.Comparison);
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

        if (view == AgentView.Proposal && _agentView != AgentView.Proposal && _snapshot is { } snapshot
            && OpenDecisionRefusal(snapshot) is null
            && snapshot.Proposals?.Any(proposal => proposal is { IsInRound: true } && proposal.PreviewId == _proposalId) != true)
        {
            _proposalId = snapshot.Proposals?.FirstOrDefault(proposal => proposal is { IsInRound: true })?.PreviewId;
        }

        _agentView = view;
        RememberOpenProposal();
        _newProposalCount = 0;
        if (view == AgentView.Proposal && _proposalId is { } id)
        {
            _markedProposalIds.Remove(id);
        }
    }

    private void BackFromComparison(bool returnToProposal)
    {
        SelectView(returnToProposal ? AgentView.Proposal : AgentView.Chat);
        _dockFocus = _agentView;
    }

    private void SetSnapshot(AgentWorkbenchSnapshot? snapshot)
    {
        if (_decisionView.StoredPreviewId is not null && snapshot is { DecisionRefusal: not null })
        {
            Coordinator.ClearDecisionRefusal(snapshot.Run.RunId);
            snapshot = snapshot with { DecisionRefusal = null };
        }

        if ((_snapshot?.DecisionRefusal ?? _lastAnnouncedDecisionRefusal) is { } refusal
            && !ReferenceEquals(refusal, snapshot?.DecisionRefusal))
        {
            _decisionView.LeaveRefusal();
            _lastAnnouncedDecisionRefusal = null;
            if (_operationMessage == refusal.Message)
            {
                _operationMessage = null;
            }
        }

        _snapshot = snapshot;
        if (snapshot is { IsPreview: false } && Guid.TryParse(snapshot.Run.RunId, out var runId) && _feedRunId != runId)
        {
            // Why: Completion refresh can be the first to show a run. Reserve it through cursor restoration.
            _feedRunId = _pendingFeedRunId = runId;
            _knownProposalIds.UnionWith((snapshot.Proposals ?? []).OfType<AgentWorkbenchProposal>().Select(proposal => proposal.PreviewId));
        }

        RememberOpenProposal();
        if (snapshot is not null)
        {
            _markedProposalIds.IntersectWith((snapshot.Proposals ?? [])
                .Where(proposal => proposal is { Status: AgentStoredProposalStatus.Pending })
                .Select(proposal => proposal.PreviewId));
        }
    }

    private void RememberOpenProposal()
    {
        if (_agentView == AgentView.Proposal && _snapshot is { } snapshot)
        {
            // Keep the selection through a refresh that drops the proposal before the decision returns.
            if ((_pendingOperations == 0 && !_decisionView.IsDecisionRunning) || _proposalId is null)
            {
                _proposalId = OpenDecisionRefusal(snapshot)?.PreviewId.Value ?? SelectedProposal(snapshot)?.PreviewId;
            }
        }
    }

    private bool HasRunningDecisionCommand(string runId) =>
        Coordinator.GetRunningCommands(runId).Any(AgentDecisionViewState.IsDecisionCommand);

    private AgentRunFeedStatus ReadFeedStatus() => _feedPoller!.Status;

    private IDisposable SubscribeToFeedStatus(Action changed) => _feedPoller!.Subscribe(() =>
    {
        var generation = _feedGeneration;
        _ = InvokeAsync(() =>
        {
            if (_disposed || generation != _feedGeneration || _feedRunId is null)
            {
                return;
            }

            if (_feedRenderPending
                || (_snapshot is { } snapshot && _renderedDecisionCommandRunning != HasRunningDecisionCommand(snapshot.Run.RunId)))
            {
                _feedRenderPending = false;
                StateHasChanged();
            }
            else
            {
                changed();
            }
        });
    });

    private Task RefreshFeedAsync() => _feedPoller!.CheckNowAsync();

    private static string FeedStorageKey(Guid runId) => $"deckflow-studio-run-feed:{runId}";

    private async Task StartFeedFromStorageAsync()
    {
        if (_disposed || _pendingFeedRunId is not { } runId)
        {
            return;
        }

        _pendingFeedRunId = null;
        var generation = _feedGeneration;
        string? value = null;
        try
        {
            value = await DeckGroupingStorage.InvokeAsync<string?>("sessionStorage.getItem", Cts.Token, FeedStorageKey(runId));
        }
        catch (Exception)
        {
            // Browser storage is optional.
        }

        if (generation == _feedGeneration && !_disposed)
        {
            AgentRunFeedCursor.TryParse(value, out _feedCursor);
            _feedPoller?.Start(runId, _feedCursor, generation);
        }
    }

    private void StopFeedPoller()
    {
        _feedGeneration++;
        _pendingOperations = 0;
        _reloadingStatus = false;
        _feedHandled = false;
        _feedRenderPending = false;
        _feedRunId = null;
        _pendingFeedRunId = null;
        _feedCursor = null;
        _feedPoller?.Stop();
    }

    internal async Task<bool> HandleFeedUpdateAsync(long generation, AgentRunFeedCheck check, AgentRunFeedPage page,
        bool deferRender = false)
    {
        var handled = false;
        await InvokeAsync(async () =>
        {
            if (generation != _feedGeneration || _disposed || _snapshot is not { } snapshot
                || !Guid.TryParse(snapshot.Run.RunId, out var runId))
            {
                return;
            }

            if (!_feedHandled || page.Events.Count > 0 || page.ResyncRequired
                || !string.Equals(check.CurrentRevisionId?.ToString(), snapshot.CurrentRevisionId, StringComparison.OrdinalIgnoreCase)
                || check.IsFinished != snapshot.SelectedFinalRevisionId.HasValue)
            {
                var refreshed = await Coordinator.RefreshStoredProposalsAsync(snapshot.Run.RunId, Cts.Token);
                if (generation != _feedGeneration || _disposed || !refreshed
                    || Coordinator.GetSnapshot(snapshot.Run.RunId) is not { } updated)
                {
                    return;
                }

                if (!_feedHandled && !page.ResyncRequired && _feedCursor is { } resumed && page.Events.Count > 0)
                {
                    // A later storage event can be a re-evaluation of a proposal the owner has already seen.
                    var history = RunFeed.Read(runId, resumed with { Sequence = 0 });
                    if (history.ResyncRequired || history.LatestSequence < page.LatestSequence)
                    {
                        return;
                    }

                    var earlierIds = history.Events
                        .Where(entry => entry.Kind == AgentRunFeedEventKind.ProposalStored && entry.Sequence <= resumed.Sequence)
                        .Select(entry => entry.PreviewId)
                        .ToHashSet(StringComparer.Ordinal);
                    foreach (var entry in page.Events)
                    {
                        if (entry.Kind == AgentRunFeedEventKind.ProposalStored && entry.PreviewId is { } id
                            && !earlierIds.Contains(id))
                        {
                            _knownProposalIds.Remove(id);
                        }
                    }
                }

                var count = 0;
                foreach (var proposal in (updated.Proposals ?? []).OfType<AgentWorkbenchProposal>())
                {
                    if (_knownProposalIds.Add(proposal.PreviewId) && proposal.Status == AgentStoredProposalStatus.Pending
                        && _markedProposalIds.Add(proposal.PreviewId))
                    {
                        count++;
                    }
                }

                if (count > 0)
                {
                    _newProposalCount = count;
                }

                SetSnapshot(updated);
                if (deferRender)
                {
                    // The check completion can render the snapshot and its status together.
                    _feedRenderPending = true;
                }
                else
                {
                    StateHasChanged();
                }
            }

            _feedHandled = true;
            var cursor = new AgentRunFeedCursor { Epoch = page.Epoch, Sequence = page.LatestSequence };
            if (cursor != _feedCursor && generation == _feedGeneration && !_disposed)
            {
                try
                {
                    await DeckGroupingStorage.InvokeVoidAsync("sessionStorage.setItem", Cts.Token,
                        FeedStorageKey(runId), cursor.ToString());
                }
                catch (Exception)
                {
                    // Browser storage is optional.
                }

                if (generation != _feedGeneration || _disposed)
                {
                    return;
                }

                _feedCursor = cursor;
            }

            handled = generation == _feedGeneration && !_disposed;
        });

        return handled;
    }

    private async Task DecideAsync(AgentWorkbenchSnapshot snapshot, AgentWorkbenchProposal proposal,
        Func<CancellationToken, Task<AgentWorkbenchResult>> operation)
    {
        if (_snapshot?.Run.RunId != snapshot.Run.RunId)
        {
            return;
        }

        var version = _loadVersion;
        _proposalId = proposal.PreviewId;
        _decisionView.BeginDecision(proposal);
        AgentWorkbenchResult? result = null;
        var handled = false;
        var deferred = false;

        AgentDecisionRefusal? MatchingRefusal(AgentWorkbenchSnapshot current) =>
            // Why: The current snapshot can contain a refusal from a different decision.
            DisplayDecisionRefusal(current) is { } refusal
            && refusal.PreviewId.Value == proposal.PreviewId && refusal.Outcome == result?.Outcome ? refusal : null;

        try
        {
            await ShowResultCoreAsync(async token =>
            {
                try
                {
                    result = await operation(token);
                    return result.Message;
                }
                catch (Exception exception)
                {
                    Logger.LogWarning("Proposal decision failed for run {RunId} with exception type {ExceptionType}.",
                        snapshot.Run.RunId, exception.GetType().Name);
                    return AgentProposalService.UnconfirmedDecisionMessage;
                }
            }, previousMessage =>
            {
                _decisionView.EndDecision(proposal, result);
                handled = true;
                if (result?.Outcome == AgentWorkbenchOutcome.Succeeded)
                {
                    _operationMessage = null;
                    FocusStoredDecision();
                }
                else if (result is not null && _snapshot is { } current
                    && HasStoredRejection(current, proposal.PreviewId))
                {
                    _operationMessage = null;
                }
                else if (_snapshot is { } refused && MatchingRefusal(refused) is { } refusal)
                {
                    _decisionView.KeepRefusedProposal(proposal);
                    // Why: A duplicate completion must keep the refusal already shown in status.
                    _operationMessage = AnnounceRefusal(refused, refusal)
                        ?? (previousMessage == refusal.Message && VisibleDecisionRefusal(refused) is null
                            ? previousMessage
                            : null);
                }

                _decisionView.ClearPendingProposal(proposal);
            });

            // Why: While the same run is loading, that load owns the refusal announcement.
            if (!handled && !_disposed && _loading && _requestedRunId == snapshot.Run.RunId
                && Coordinator.GetSnapshot(snapshot.Run.RunId) is { } loadingSnapshot
                && MatchingRefusal(loadingSnapshot) is { } loadingRefusal)
            {
                _reloadDecisionRefusal = (proposal, loadingRefusal);
                deferred = true;
            }
            // Why: A reload invalidates the original result handler, but the owner can still see this run.
            else if (!handled && !_disposed && RenderedRun?.Run.RunId == snapshot.Run.RunId
                && Coordinator.GetSnapshot(snapshot.Run.RunId) is { } refreshed
                && MatchingRefusal(refreshed) is { } lateRefusal)
            {
                SetSnapshot(refreshed);
                // Why: Setting the snapshot can clear its refusal after a stored decision.
                if (_snapshot is { } current && ReferenceEquals(current.DecisionRefusal, lateRefusal))
                {
                    // Why: Opening another run discards the pending click even if the owner later returns.
                    if (_decisionView.IsPendingProposal(proposal))
                    {
                        _decisionView.KeepRefusedProposal(proposal);
                    }

                    // Why: The banner may already announce the refusal while another operation owns the status.
                    _operationMessage = AnnounceRefusal(current, lateRefusal) ?? _operationMessage;
                }
            }
        }
        finally
        {
            // Why: Only the load may release a click handed off to it.
            if (!deferred)
            {
                _decisionView.ClearPendingProposal(proposal);
            }

            if (!handled)
            {
                _decisionView.EndDecision(proposal, null);
            }
        }

        if (version == _loadVersion && !_disposed && _runCompletion is { } completion
            && _decisionView.EndedAwaitedCall is not null)
        {
            if (completion.Busy)
            {
                completion.Pending = true;
            }
            else
            {
                CompletionRefresh = RefreshOnCompletionAsync(completion);
                await CompletionRefresh;
            }
        }
        else if (handled && version == _loadVersion && !_disposed && _feedPoller is not null)
        {
            if (result?.Outcome == AgentWorkbenchOutcome.Succeeded)
            {
                StateHasChanged();
            }

            await RefreshFeedAsync();
        }

        if (version == _loadVersion)
        {
            FocusAfterDecision(snapshot, proposal);
        }
    }

    private void FocusAfterDecision(AgentWorkbenchSnapshot snapshot, AgentWorkbenchProposal proposal)
    {
        if (_decisionView.StoredPreviewId is null && _agentView == AgentView.Proposal && _snapshot is { } updated
            && (SelectedProposal(updated) is not { } selected || selected.PreviewId != proposal.PreviewId
                || (CanShowDecisionControls(snapshot, proposal)
                    && (OpenDecisionRefusal(updated) is not null || !CanShowDecisionControls(updated, selected)))))
        {
            _dockFocus = _agentView;
        }
    }

    private bool CanShowDecisionControls(AgentWorkbenchSnapshot snapshot, AgentWorkbenchProposal proposal)
    {
        var (accept, reject) = Coordinator.GetDecisionAvailability(snapshot, proposal, null);
        return accept.Visible || reject.Visible;
    }

    private void FocusStoredDecision()
    {
        if (_agentView == AgentView.Proposal)
        {
            _dockFocus = null;
            _focusStoredDecision = true;
        }
    }

    private AgentLastDecision? GetStoredDecision(AgentWorkbenchSnapshot snapshot)
    {
        var proposal = snapshot.Proposals?.FirstOrDefault(item => item is not null
            && item.PreviewId == _decisionView.StoredPreviewId);
        if (proposal is not { DecisionOutcome: { } outcome, DecidedAt: { } decidedAt })
        {
            return null;
        }

        var revisionId = proposal.CandidateRevisionId;
        var revision = outcome == AgentProposalDecisionOutcome.Accepted
            ? snapshot.Revisions?.FirstOrDefault(entry => entry?.Id == revisionId)?.Label
                ?? (revisionId == snapshot.CurrentRevisionId ? snapshot.Run.CurrentRevisionLabel : null)
            : null;
        return new(outcome, decidedAt, proposal.DecisionReason, proposal.Adds, proposal.Removes, revision);
    }

    private static bool HasStoredRejection(AgentWorkbenchSnapshot snapshot, string? previewId) =>
        previewId is not null && snapshot.Proposals?.Any(proposal => proposal is { DecisionOutcome: AgentProposalDecisionOutcome.RefusedByStore }
            && proposal.PreviewId == previewId) == true;

    private string? AnnounceRefusal(AgentWorkbenchSnapshot current, AgentDecisionRefusal refusal)
    {
        // Why: The visible banner and the status sentence share the announcement.
        if (VisibleDecisionRefusal(current) is not null || ReferenceEquals(refusal, _lastAnnouncedDecisionRefusal))
        {
            return null;
        }

        _lastAnnouncedDecisionRefusal = refusal;
        return refusal.Message;
    }

    private static AgentDecisionRefusal? DisplayDecisionRefusal(AgentWorkbenchSnapshot snapshot) =>
        snapshot.DecisionRefusal is { } refusal && !HasStoredRejection(snapshot, refusal.PreviewId.Value) ? refusal : null;

    private AgentDecisionRefusal? OpenDecisionRefusal(AgentWorkbenchSnapshot snapshot) =>
        !_decisionView.IsClosed && DisplayDecisionRefusal(snapshot) is { } refusal
        && (_proposalId is null || _proposalId == refusal.PreviewId.Value) ? refusal : null;

    private AgentDecisionRefusal? VisibleDecisionRefusal(AgentWorkbenchSnapshot snapshot) =>
        _agentView == AgentView.Proposal ? OpenDecisionRefusal(snapshot) : null;

    private AgentWorkbenchProposal? SelectedProposal(AgentWorkbenchSnapshot snapshot)
    {
        if (_decisionView.IsClosed)
        {
            return null;
        }

        if (OpenDecisionRefusal(snapshot) is { } refusal)
        {
            var stored = snapshot.Proposals?.FirstOrDefault(proposal => proposal?.PreviewId == refusal.PreviewId.Value);
            return _decisionView.GetRefusedProposal(refusal, stored);
        }

        return snapshot.Proposals?.FirstOrDefault(proposal => proposal is not null && proposal.PreviewId == _proposalId)
            ?? _decisionView.GetAwaitedProposal(_proposalId)
            ?? snapshot.Proposals?.FirstOrDefault(proposal => proposal is { IsInRound: true });
    }

    private void ShowCurrentProposals()
    {
        if (_snapshot is not { DecisionRefusal: not null } snapshot)
        {
            return;
        }

        ClearDecisionRefusal(snapshot);
        var pending = _snapshot?.Proposals?.FirstOrDefault(proposal =>
            proposal is { IsInRound: true, Status: AgentStoredProposalStatus.Pending });
        if (pending is not null)
        {
            SelectProposal(pending.PreviewId);
        }
        else
        {
            _proposalId = null;
            _decisionView.Close();
        }

        _focusProposalList = true;
    }

    private void ClearDecisionRefusal(AgentWorkbenchSnapshot snapshot)
    {
        Coordinator.ClearDecisionRefusal(snapshot.Run.RunId);
        SetSnapshot(Coordinator.GetSnapshot(snapshot.Run.RunId) ?? snapshot with { DecisionRefusal = null });
    }

    private void SelectProposal(string id)
    {
        _decisionView.SelectProposal();
        _proposalId = id;
        _markedProposalIds.Remove(id);
        _newProposalCount = 0;
    }

    private static string DecklistDownload(string text) =>
        $"data:text/plain;charset=utf-8;base64,{Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(text))}";

    private static string StageLabel(AgentView view) => view == AgentView.Proposal ? "Proposal review" : view.ToString();

    private static string AriaBool(bool value) => value ? "true" : "false";
}
