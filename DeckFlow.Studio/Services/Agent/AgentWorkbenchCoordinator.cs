using System.Collections.Concurrent;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Core.Knowledge;
using DeckFlow.Studio.Models.Agent;
using RunSummary = DeckFlow.Studio.Models.Agent.AgentRunSummary;

namespace DeckFlow.Studio.Services.Agent;

/// <summary>Loads Workbench state and dispatches owner actions through the agent contracts.</summary>
/// <param name="runs">Loads and initializes runs.</param>
/// <param name="observations">Provides evidence about deck revisions.</param>
/// <param name="proposals">Executes proposal and revision actions.</param>
/// <param name="policy">Reports the configured autonomy level and enforcement.</param>
/// <param name="failures">Finds the diagnostic recorded for a failed CLI call.</param>
/// <param name="readStatus">Reports stale runs and skipped folders.</param>
/// <param name="inFlight">Tracks commands running for each run.</param>
/// <param name="timeProvider">Supplies the current time.</param>
/// <param name="storeReader">Reads committed reservations for exhausted runs.</param>
/// <param name="logger">Reports failed reads of budget timing data.</param>
/// <param name="services">Provides the scoped cache populated by the run service.</param>
public sealed class AgentWorkbenchCoordinator(
    IAgentRunService runs,
    IAgentObservationService observations,
    IAgentProposalService proposals,
    IAgentExecutionPolicy policy,
    AgentCliFailureJournal failures,
    AgentWorkbenchReadStatus readStatus,
    AgentCliInFlightRegistry inFlight,
    TimeProvider timeProvider,
    AgentRunStoreReader storeReader,
    ILogger<AgentWorkbenchCoordinator> logger,
    IServiceProvider? services = null)
{
    private readonly AgentRunReadCache? _readCache = services?.GetService<AgentRunReadCache>();
    private readonly ConcurrentDictionary<string, RunSummary> _library = new();
    private readonly ConcurrentDictionary<string, RunView> _runs = new();
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _readGates = new();
    private readonly ConcurrentDictionary<(string, AgentWorkbenchOperation), Lazy<Task<string>>> _pending = new();

    private readonly Dictionary<string, AgentCliFailure> _loadFailures = [];
    private long _latestLoad;

    private sealed class EmptySubscription : IDisposable
    {
        internal static readonly EmptySubscription Instance = new();

        public void Dispose()
        {
        }
    }

    private sealed record RunView(
        AgentWorkbenchSnapshot Snapshot,
        AgentRunStatusSummary? Status = null,
        AgentProposalPreview? Proposal = null,
        AgentRevisionChangeSet? Changes = null,
        IReadOnlyList<AgentRunDeckEntry>? ProposalDeck = null,
        IReadOnlyList<AgentRunRevisionLineageEntry>? RevisionHistory = null,
        string? HistoryFailure = null,
        string? DetailFailure = null,
        (DateTimeOffset? Observations, DateTimeOffset? Proposals, DateTimeOffset? AcceptedRevisions) RunOutTimes = default,
        AgentConstraints? Constraints = null,
        bool FinishReadFailed = false);

    /// <summary>Whether the run library is showing sample runs.</summary>
    public bool IsPreviewLibrary { get; private set; }

    /// <summary>The failure of the most recently requested load, if that load failed.</summary>
    public AgentCliFailure? LastLoadFailure { get; private set; }

    /// <summary>Returns the failure of the most recent load started for the specified run.</summary>
    /// <param name="runId">The identifier of the run to look up.</param>
    public AgentCliFailure? GetLoadFailure(string runId)
    {
        var key = Guid.TryParse(runId, out var id) ? id.ToString() : runId;
        lock (_loadFailures)
        {
            return _loadFailures.GetValueOrDefault(key);
        }
    }

    /// <summary>Returns the history and revision detail failure sentences for the specified run.</summary>
    internal (string? History, string? Detail) GetRevisionFailures(string runId)
    {
        var key = Guid.TryParse(runId, out var id) ? id.ToString() : runId;
        var view = _runs.GetValueOrDefault(key);
        return (view?.HistoryFailure, view?.DetailFailure);
    }

    /// <summary>The failure sentence from the last library listing, if it failed.</summary>
    internal string? ListingFailure { get; private set; }

    /// <summary>The number of folders omitted from the last successful listing.</summary>
    public int SkippedRunFolders => readStatus.SkippedRunFolders;

    /// <summary>Returns the last successful read time when the run is marked stale.</summary>
    /// <param name="runId">The identifier of the run to look up.</param>
    public DateTimeOffset? GetStaleSince(string runId)
    {
        if (!Guid.TryParse(runId, out var id) || GetSnapshot(runId) is not { } snapshot)
        {
            return null;
        }

        DateTimeOffset?[] marks =
        [
            readStatus.GetStaleSince(id, AgentRunService.StatusKind),
            readStatus.GetStaleSince(id, AgentRunService.SettingsKind),
            readStatus.GetStaleSince(id, AgentRunService.HistoryKind),
            Guid.TryParse(snapshot.CurrentRevisionId, out var revisionId)
                ? readStatus.GetStaleSince(id, AgentRunService.RevisionKind(revisionId)) : null
        ];
        return marks.Min();
    }

    /// <summary>Returns commands currently running for the specified run.</summary>
    /// <param name="runId">The identifier of the run to look up.</param>
    public IReadOnlyList<AgentCliInFlightCall> GetRunningCommands(string runId) =>
        Guid.TryParse(runId, out var id) ? inFlight.Running(id) : [];

    /// <summary>Subscribes to command completion for the specified run until disposed.</summary>
    /// <param name="runId">The identifier of the run to observe.</param>
    /// <param name="onEnded">The callback invoked after a command ends.</param>
    public IDisposable SubscribeRunningCommandEnded(string runId, Action onEnded) =>
        Guid.TryParse(runId, out var id) ? inFlight.SubscribeCompleted(id, _ => onEnded()) : EmptySubscription.Instance;

    private string AutonomyLabel => policy.IsEnforced ? AgentDisplayText.Format(policy.Level) : $"{AgentDisplayText.Format(policy.Level)} (not enforced)";

    /// <summary>Loads the run library, using sample runs when the service is disconnected.</summary>
    /// <param name="cancellationToken">Cancels loading the run library.</param>
    public async Task<IReadOnlyList<RunSummary>> ListRunsAsync(CancellationToken cancellationToken = default)
    {
        var result = await runs.ListRunsAsync(new(), cancellationToken);
        IsPreviewLibrary = result.Outcome == AgentWorkbenchOutcome.NotConnected;
        ListingFailure = result.Outcome is AgentWorkbenchOutcome.Succeeded or AgentWorkbenchOutcome.NotConnected
            ? null : result.Message;
        if (IsPreviewLibrary)
        {
            return PreviewAgentWorkbenchData.CreateRuns();
        }

        var library = result.Value?.Select(run => new RunSummary(run.RunId.ToString(),
            AgentRunDisplayName.Format(run.RunId, run.CommanderNames, run.Mode, run.StartedAt, timeProvider.LocalTimeZone, run.DisplayName),
            run.CommanderNames ?? [], run.Mode,
            RevisionLabel(run.CurrentRevisionId, KnownRevisionLabel(GetSnapshot(run.RunId.ToString()), run.CurrentRevisionId)),
            AgentDisplayText.Format(run.State), run.LastActivity)
        {
            StaleSince = readStatus.GetStaleSince(run.RunId, AgentRunService.SummaryKind)
        }).ToArray() ?? [];
        foreach (var run in library)
        {
            _library[run.RunId] = run;
        }

        return library;
    }

    private readonly AgentFirstActionCheck _firstAction = new(storeReader);

    internal bool? ReadFirstAction(string runId) =>
        Guid.TryParse(runId, out var id) ? _firstAction.Read(id) : null;

    internal Task<AgentWorkbenchSnapshot?> RefreshAfterFirstActionAsync(string runId, CancellationToken token) =>
        LoadAsync(runId, token, refresh: true);

    /// <summary>Loads the Workbench snapshot for the requested run.</summary>
    /// <param name="runId">The identifier from the run library or URL.</param>
    /// <param name="cancellationToken">Cancels loading the run snapshot.</param>
    public Task<AgentWorkbenchSnapshot?> LoadAsync(string runId, CancellationToken cancellationToken = default) =>
        LoadAsync(runId, cancellationToken, refresh: false);

    private async Task<AgentWorkbenchSnapshot?> LoadAsync(string runId, CancellationToken cancellationToken, bool refresh)
    {
        var parsed = Guid.TryParse(runId, out var id);
        var key = parsed ? id.ToString() : runId;
        var load = BeginLoad();

        return await ReadRunAsync(key, id, cancellationToken,
            () => LoadRunAsync(runId, key, id, load, cancellationToken, refresh));
    }

    private async Task<AgentWorkbenchSnapshot?> ReadRunAsync(string key, Guid id, CancellationToken token,
        Func<Task<AgentWorkbenchSnapshot?>> read)
    {
        if (id == Guid.Empty)
        {
            ResetRunFailure(key);
            return await read();
        }

        // Why: An overlapping read could change the stale notes and failure sentences the page reads under a view it did not produce.
        var gate = _readGates.GetOrAdd(key, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(token);
        try
        {
            ResetRunFailure(key);
            return await read();
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<AgentWorkbenchSnapshot?> LoadRunAsync(string runId, string key, Guid id, long load,
        CancellationToken cancellationToken, bool refresh)
    {
        if (refresh && !_runs.ContainsKey(id == Guid.Empty ? runId : key))
        {
            return null;
        }

        if (id == Guid.Empty)
        {
            await ListRunsAsync(cancellationToken);
            return IsPreviewLibrary ? LoadPreview(runId) : null;
        }

        var result = await runs.GetStatusAsync(id, cancellationToken);
        if (result.Outcome is not (AgentWorkbenchOutcome.Succeeded or AgentWorkbenchOutcome.NotConnected))
        {
            var failure = failures.Find(result.OperationId) ??
                new(result.Message, result.ErrorCode?.ToString() ?? "none", result.OperationId, []);
            lock (_loadFailures)
            {
                _loadFailures[key] = failure;

                if (_latestLoad == load)
                {
                    LastLoadFailure = failure;
                }
            }

            if (readStatus.IsStale(id, AgentRunService.StatusKind) && _runs.TryGetValue(key, out var previous))
            {
                return previous.Snapshot;
            }

            _runs.TryRemove(key, out _);
            return null;
        }

        if (refresh && !_runs.ContainsKey(key))
        {
            return null;
        }

        if (result.Outcome == AgentWorkbenchOutcome.NotConnected)
        {
            return LoadPreview(runId);
        }

        if (result.Value is not { } status)
        {
            _runs.TryRemove(key, out _);
            return null;
        }

        return await LoadStatusAsync(key, status, cancellationToken, refresh);
    }

    private long BeginLoad()
    {
        lock (_loadFailures)
        {
            var load = ++_latestLoad;
            LastLoadFailure = null;
            return load;
        }
    }

    private void ResetRunFailure(string key)
    {
        lock (_loadFailures)
        {
            _loadFailures.Remove(key);
        }
    }

    private AgentWorkbenchSnapshot? LoadPreview(string runId)
    {
        if (PreviewAgentWorkbenchData.Find(runId) is not { } preview)
        {
            return null;
        }

        var snapshot = preview with { Run = preview.Run with { AutonomyLabel = AutonomyLabel } };
        _runs[runId] = new(snapshot);
        return snapshot;
    }

    /// <summary>Returns the most recent in-memory snapshot for the specified run.</summary>
    /// <param name="runId">The identifier of the run to look up.</param>
    public AgentWorkbenchSnapshot? GetSnapshot(string runId) =>
        _runs.GetValueOrDefault(Guid.TryParse(runId, out var id) ? id.ToString() : runId)?.Snapshot;

    private async Task<AgentRunOutcome?> ReadFinishOutcomeAsync(Guid runId, Guid selectedRevisionId, CancellationToken token)
    {
        try
        {
            var result = await runs.GetOutcomeAsync(runId, token);
            token.ThrowIfCancellationRequested();
            if (result.Value is { IsFinalized: true } outcome && outcome.SelectedRevisionId == selectedRevisionId)
            {
                return outcome;
            }

            logger.LogWarning("Finish evidence read failed for run {RunId} revision {RevisionId} with outcome {Outcome}.",
                runId, selectedRevisionId, result.Outcome);
        }
        catch (Exception exception)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                logger.LogWarning("Finish evidence read failed with exception type {ExceptionType}.", exception.GetType().Name);
            }
            catch (Exception)
            {
                // A logging provider failure must still leave the owner with a usable run.
            }
        }

        return null;
    }

    private async Task<AgentWorkbenchSnapshot?> LoadStatusAsync(string runId, AgentRunStatus status, CancellationToken token, bool refresh)
    {
        var history = await runs.GetRevisionHistoryAsync(status.RunId, token);
        var detail = await runs.GetRevisionAsync(status.RunId, status.Status.CurrentRevisionId, token);
        var previous = _runs.GetValueOrDefault(runId);
        // Why: An operation refresh must not recreate a run evicted while its deck was loading.
        if (refresh && previous is null)
        {
            return null;
        }

        var selectedRevision = status.Status.SelectedRevisionId;
        IReadOnlyList<string> finishGaps = [];
        AgentEvaluationStoppingReason? finishReason = null;
        var finishReadFailed = false;
        if (selectedRevision is { } selected)
        {
            if (previous?.Snapshot.SelectedFinalRevisionId == selected && (refresh || !previous.FinishReadFailed))
            {
                finishReason = previous.Snapshot.StoppingReason;
                finishGaps = previous.Snapshot.FinishEvidenceGaps;
                finishReadFailed = previous.FinishReadFailed;
            }
            else
            {
                var outcome = await ReadFinishOutcomeAsync(status.RunId, selected, token);
                finishReadFailed = outcome is null;
                finishReason = outcome?.StoppingReason;
                finishGaps = outcome is null
                    ? [AgentRevisionExport.UnreadableFinishEvidence]
                    : AgentRevisionExport.FormatFinishUncertainties(outcome.Uncertainties.Count);

                previous = _runs.GetValueOrDefault(runId);
                if (refresh && previous is null)
                {
                    return null;
                }
            }
        }

        var summary = _library.GetValueOrDefault(runId);
        var current = status.Status.CurrentRevisionId.ToString();
        var revisionDetail = detail.Value;
        string Label(Guid id) => RevisionLabel(id, HistoryLabel(history.Value, id), LineageLabel(revisionDetail, id));
        // Why: A status response may identify a deck snapshot from a different revision.
        var deck = status.DecklistRevisionId == status.Status.CurrentRevisionId ? status.Decklist
            : revisionDetail is not null && revisionDetail.Lineage.RevisionId == status.Status.CurrentRevisionId
                ? revisionDetail.Decklist : null;
        var currentDetail = revisionDetail?.Lineage.RevisionId == status.Status.CurrentRevisionId ? revisionDetail : null;
        var detailState = currentDetail?.CardDetailState ?? AgentCardDetailState.Unreadable;
        var detailsById = detailState == AgentCardDetailState.Unreadable
            ? new Dictionary<Guid, AgentRunDeckEntry>()
            : currentDetail!.Decklist.DistinctBy(card => card.CardId).ToDictionary(card => card.CardId);
        var cards = MapDeckRows(deck ?? [], detailsById, status.Constraints);
        var evaluation = revisionDetail is not null && revisionDetail.Lineage.RevisionId == status.Status.CurrentRevisionId
            ? revisionDetail.Evaluation : null;
        var proposal = previous?.Proposal;
        var changes = previous?.Changes;
        var previousProposal = previous?.Snapshot.Proposals.FirstOrDefault();
        string ProposalLabel(Guid id) => RevisionLabel(id, HistoryLabel(history.Value, id),
            LineageLabel(revisionDetail, id) ?? (id == proposal?.BaseRevisionId
                ? previousProposal?.BaseRevisionLabel : previousProposal?.CandidateRevisionLabel));
        var settings = _readCache is not null
            && _readCache.TryGet<AgentRunSpec>(status.RunId, AgentRunService.SettingsKind, out var spec, out _)
            ? spec : null;
        var commandZone = cards.Where(card => card.Zone == AgentZone.CommandZone);
        var commanders = summary?.Commanders ?? (settings?.Commanders is { Count: > 0 } slots
            ? slots.OrderBy(commander => commander.Slot)
                .Join(commandZone, commander => (Guid?)commander.CardId, card => card.CardId, (_, card) => card.Name)
                .ToArray()
            : commandZone.Select(card => card.Name).ToArray());
        var startedAt = settings?.Authorization.Budget.StartedAt ?? default;
        var snapshot = new AgentWorkbenchSnapshot(false,
            new(runId, summary?.DisplayName ?? AgentRunDisplayName.Format(status.RunId, commanders, status.Mode,
                startedAt == default ? null : startedAt, timeProvider.LocalTimeZone),
                commanders,
                status.Mode, Label(status.Status.CurrentRevisionId), cards.Sum(card => card.Quantity), DeckLegality.CommanderDeckSize,
                AgentDisplayText.Format(status.Status.State), AgentDisplayText.Format(status.KnowledgeSource), AutonomyLabel, status.Pool),
            cards, MapProposal(proposal, status.Status.CurrentRevisionId, changes, previous?.ProposalDeck ?? deck ?? [], ProposalLabel),
            evaluation?.Gates.Select(MapGate).ToArray() ?? [],
            evaluation?.Goals.Select(MapGoal).ToArray() ?? [],
            [],
            history.Value?.Select(revision => new AgentRevisionEntry(revision.RevisionId.ToString(),
                Label(revision.RevisionId), revision.ParentRevisionId?.ToString(), revision.CreatedAt)).ToArray() ?? [],
            [])
        {
            CurrentRevisionId = current,
            HasCurrentDeck = deck is not null,
            CardDetailState = detailState,
            CategoryDataAvailable = currentDetail?.CategoryDataAvailable ?? false,
            CurrentRevisionStatus = evaluation?.Decision == AgentEvaluationDecision.Rejected
                ? AgentDisplayStatus.Fail : AgentDisplayStatus.Unknown,
            StoppingReason = selectedRevision is not null ? finishReason : evaluation?.StoppingReason
                ?? (previous?.Snapshot.SelectedFinalRevisionId is null ? previous?.Snapshot.StoppingReason : null),
            Evidence = previous?.Snapshot.Evidence ?? [],
            EvidenceFailure = previous?.Snapshot.EvidenceFailure,
            FinishEvidenceGaps = finishGaps,
            Activity = previous?.Snapshot.Activity ?? [],
            Comparisons = previous?.Snapshot.Comparisons ?? [],
            GoldfishNotApplicable = !status.Goldfish.IsValid
        };

        snapshot = MapStatusSummary(snapshot, status.Status);
        _runs[runId] = new(snapshot, status.Status, proposal, changes, previous?.ProposalDeck, history.Value,
            history.Value is null ? history.Message : null, detail.Value is null ? detail.Message : null,
            ReadRunOutTimes(status.RunId, status.Status), status.Constraints, finishReadFailed);
        return snapshot;
    }

    private static AgentDeckCardRow[] MapDeckRows(IEnumerable<AgentRunDeckEntry> deck,
        IReadOnlyDictionary<Guid, AgentRunDeckEntry> details, AgentConstraints? constraints) =>
        AgentDeckRowMapper.Map(deck, details,
            constraints?.LockedCards.Select(card => card.CardId).ToHashSet(),
            constraints?.RequiredPackages.SelectMany(package => package.Cards).Select(card => card.CardId).ToHashSet());

    private static string RevisionLabel(Guid id, string? historyLabel = null, string? detailLabel = null) =>
        id == Guid.Empty ? "Revision not available"
            : !string.IsNullOrWhiteSpace(historyLabel) ? historyLabel
            : !string.IsNullOrWhiteSpace(detailLabel) ? detailLabel
            : $"Revision {id.ToString("N")[..8]}";

    private static string? HistoryLabel(IReadOnlyList<AgentRunRevisionLineageEntry>? history, Guid id) =>
        history?.FirstOrDefault(revision => revision.RevisionId == id)?.Label;

    private static string? LineageLabel(AgentRunRevisionDetail? detail, Guid id) =>
        detail is not null && detail.Lineage.RevisionId == id ? detail.Lineage.Label : null;

    private static string? KnownRevisionLabel(AgentWorkbenchSnapshot? snapshot, Guid id) =>
        snapshot?.Revisions.FirstOrDefault(revision => revision.Id == id.ToString())?.Label
        ?? (snapshot is not null && snapshot.CurrentRevisionId == id.ToString() ? snapshot.Run.CurrentRevisionLabel : null);

    private static AgentDisplayStatus GoalStatus(AgentGoalEvaluation goal) => goal switch
    {
        { MeetsBounds: false } or { Status: AgentGoalEvaluationStatus.RegressionBeyondTolerance } => AgentDisplayStatus.Fail,
        { Measurement.Status: AgentEvidenceStatus.Partial } => AgentDisplayStatus.Provisional,
        { Measurement.Status: AgentEvidenceStatus.NoData } => AgentDisplayStatus.NoData,
        { Measurement.Status: AgentEvidenceStatus.Unavailable } => AgentDisplayStatus.Unavailable,
        { Status: AgentGoalEvaluationStatus.Assessed } => AgentDisplayStatus.Assessed,
        { MeetsBounds: true, Measurement.Status: AgentEvidenceStatus.Available } => goal.Status switch
        {
            AgentGoalEvaluationStatus.Improved or AgentGoalEvaluationStatus.ToleratedRegression => AgentDisplayStatus.Pass,
            AgentGoalEvaluationStatus.Neutral => goal.Goal.Floor.HasValue || goal.Goal.Ceiling.HasValue
                || goal.Goal.Direction == AgentGoalDirection.Maintain
                    ? AgentDisplayStatus.Pass : AgentDisplayStatus.NoMeasuredImprovement,
            _ => AgentDisplayStatus.Unknown
        },
        _ => AgentDisplayStatus.Unknown
    };

    private static AgentBudgetCounter MapBudget(string label, AgentBudgetCounterSnapshot budget) =>
        new(label, budget.Used, budget.Limit, budget.Remaining, budget.Exhausted);

    // Why: Diagnostic is an inherited violation on a non-final revision. Not applicable describes an
    // observation tool that did not run, and only an observation result can mark evidence provisional.
    private static AgentEvaluationRow MapGate(AgentEvaluationGate gate) =>
        new(gate.Reason, gate.Status switch
        {
            AgentEvaluationGateStatus.Passed => AgentDisplayStatus.Pass,
            AgentEvaluationGateStatus.Failed => AgentDisplayStatus.Fail,
            AgentEvaluationGateStatus.Diagnostic => AgentDisplayStatus.Inherited,
            _ => AgentDisplayStatus.Unknown
        }, null, null, default);

    private static AgentEvaluationRow MapGoal(AgentGoalEvaluation goal) =>
        new(AgentDisplayText.Format(goal.Goal.Kind), GoalStatus(goal), FormatGoalValue(goal.Measurement?.Before),
            FormatGoalValue(goal.Measurement?.After), goal.Goal.Unit)
        { Detail = goal.Reason };

    private static string? FormatGoalValue(decimal? value) => value?.ToString("0.##");

    private static IReadOnlyList<AgentWorkbenchProposal> MapProposal(AgentProposalPreview? proposal, Guid current,
        AgentRevisionChangeSet? changes, IReadOnlyList<AgentRunDeckEntry> deck, Func<Guid, string> label)
    {
        if (proposal is null)
        {
            return [];
        }

        var evaluation = proposal.Evaluation;
        var eligibility = AgentProposalAcceptance.CanAccept(evaluation, proposal.BaseRevisionId == current);
        var gates = evaluation.Gates.Select(MapGate).ToArray();
        var gateStatus = gates.Any(gate => gate.Status == AgentDisplayStatus.Fail) ? AgentDisplayStatus.Fail
            : gates.Count(gate => gate.Status == AgentDisplayStatus.Pass) > 0
                && gates.All(gate => gate.Status is AgentDisplayStatus.Pass or AgentDisplayStatus.Inherited)
                    ? AgentDisplayStatus.Pass : AgentDisplayStatus.Unknown;

        return [new(proposal.PreviewId.Value ?? "", proposal.BaseRevisionId.ToString(),
            proposal.CandidateRevisionId.ToString(), MapChanges(changes?.Adds), MapChanges(changes?.Removes),
            eligibility.Allowed, proposal.BaseRevisionId != current, gateStatus, proposal.Rationale ?? "")
        {
            BaseRevisionLabel = label(proposal.BaseRevisionId),
            CandidateRevisionLabel = label(proposal.CandidateRevisionId),
            Goals = evaluation.Goals.Select(MapGoal).ToArray(),
            Gates = gates,
            MeasuredEvidence = evaluation.Goals.Where(goal => goal.Measurement is not null).Select(goal => goal.Reason).ToArray(),
            QualitativeJudgment = proposal.QualitativeJudgment.Select(judgment => judgment.Reason).ToArray(),
            Unknowns = evaluation.Gates.Where(gate => gate.Status == AgentEvaluationGateStatus.Unknown).Select(gate => gate.Reason)
                .Concat(evaluation.Goals.Where(goal => goal.Status == AgentGoalEvaluationStatus.Unknown).Select(goal => goal.Reason)).ToArray(),
            TradeOffs = evaluation.TradeOffs.Select(goal => goal.Reason).ToArray(),
            EvidenceSources = evaluation.Goals.SelectMany(goal => goal.EvidenceIds)
                .Concat(proposal.QualitativeJudgment.SelectMany(judgment => judgment.EvidenceIds))
                .Distinct().Select(id => id.ToString()).ToArray()
        }];

        IReadOnlyList<AgentCardChange> MapChanges(IReadOnlyList<AgentCardQuantity>? rows) =>
            rows?.Select(card => new AgentCardChange(deck.FirstOrDefault(entry => entry.CardId == card.CardId)?.Name
                ?? card.CardId.ToString(), card.Quantity, card.Zone)).ToArray() ?? [];
    }

    /// <summary>Selects the comparison operation available for the run.</summary>
    /// <param name="snapshot">The snapshot of the run to compare.</param>
    public AgentWorkbenchOperation CompareOperation(AgentWorkbenchSnapshot snapshot) =>
        IsVisible(snapshot, AgentWorkbenchOperation.CompareAnalyze)
            ? AgentWorkbenchOperation.CompareAnalyze
            : AgentWorkbenchOperation.CompareRevisions;

    /// <summary>Checks whether the operation catalog allows the owner to see the action.</summary>
    /// <param name="snapshot">The snapshot that supplies the run mode and pool.</param>
    /// <param name="operation">The action to check.</param>
    public bool IsVisible(AgentWorkbenchSnapshot snapshot, AgentWorkbenchOperation operation) =>
        AgentWorkbenchOperationCatalog.IsAllowed(operation, snapshot.Run.Mode, snapshot.Run.CandidatePool, AgentWorkbenchCaller.Owner);

    /// <summary>Checks whether the action can be dispatched for the run.</summary>
    /// <param name="snapshot">The snapshot of the run to act on.</param>
    /// <param name="operation">The action to check.</param>
    /// <param name="historicalRevision">The selected historical revision identifier for actions that require one.</param>
    public bool IsEnabled(AgentWorkbenchSnapshot snapshot, AgentWorkbenchOperation operation, string? historicalRevision = null)
        => !_pending.ContainsKey((snapshot.Run.RunId, operation)) && CanDispatch(snapshot, operation, historicalRevision);

    internal bool IsEnabledForRender(AgentWorkbenchSnapshot snapshot, AgentWorkbenchOperation operation,
        AgentRunLimitState? limit, string? historicalRevision = null) =>
        !_pending.ContainsKey((snapshot.Run.RunId, operation))
        && CanDispatch(snapshot, operation, historicalRevision, _runs.GetValueOrDefault(snapshot.Run.RunId), limit);

    internal AgentRunLimitState? GetLimitState(AgentWorkbenchSnapshot snapshot) =>
        GetLimitState(snapshot, _runs.GetValueOrDefault(snapshot.Run.RunId));

    private AgentRunLimitState? GetLimitState(AgentWorkbenchSnapshot snapshot, RunView? view) =>
        view?.Status is { } status
            ? new(status, timeProvider.GetUtcNow(), timeProvider.LocalTimeZone, snapshot.IsPreview,
                view.RunOutTimes.Observations, view.RunOutTimes.Proposals, view.RunOutTimes.AcceptedRevisions)
            : null;

    private (DateTimeOffset? Observations, DateTimeOffset? Proposals, DateTimeOffset? AcceptedRevisions)
        ReadRunOutTimes(Guid runId, AgentRunStatusSummary status)
    {
        if (status.State != AgentWorkbenchRunState.BudgetExhausted)
        {
            return default;
        }

        var read = storeReader.ReadRun(runId);
        if (read.Value is { } state)
        {
            return state.Reservations.Any(reservation => reservation?.Cost is null)
                ? default
                : AgentRunBudgetRule.GetRunOutTimes(state);
        }

        logger.LogWarning("Could not read budget timing data for run {RunId} ({ReadStatus}).", runId, read.Status);
        return default;
    }

    private bool CanDispatch(AgentWorkbenchSnapshot snapshot, AgentWorkbenchOperation operation, string? historicalRevision)
    {
        var view = _runs.GetValueOrDefault(snapshot.Run.RunId);
        return CanDispatch(snapshot, operation, historicalRevision, view, GetLimitState(snapshot, view));
    }

    private bool CanDispatch(AgentWorkbenchSnapshot snapshot, AgentWorkbenchOperation operation,
        string? historicalRevision, RunView? view, AgentRunLimitState? limit)
    {
        return view?.Status is not null && !snapshot.IsPreview && IsVisible(snapshot, operation)
            && view.Snapshot.CurrentRevisionId == snapshot.CurrentRevisionId
            && limit?.IsBlocked(operation) == false
            && GetOperationUnavailableReason(snapshot, operation, limit) is null
            && (operation != AgentWorkbenchOperation.Apply || view.Snapshot.Proposals.Any(proposal => proposal.IsEligible))
            && (operation != AgentWorkbenchOperation.Reject || view.Proposal is not null)
            && (operation != AgentWorkbenchOperation.Rollback || IsAncestor(snapshot, historicalRevision))
            && (operation != AgentWorkbenchOperation.CompareRevisions
                || (historicalRevision != snapshot.CurrentRevisionId
                    && (snapshot.Revisions.Any(revision => revision.Id == historicalRevision)
                        || snapshot.Proposals.Any(proposal => proposal.CandidateRevisionId == historicalRevision && !proposal.IsStale))));
    }

    internal string? GetOperationUnavailableReason(AgentWorkbenchSnapshot snapshot, AgentWorkbenchOperation operation,
        AgentRunLimitState? limit) => snapshot.IsPreview ? null : operation switch
        {
            AgentWorkbenchOperation.Finish when limit?.RunState == AgentWorkbenchRunState.Finalized =>
                "This run is already finished.",
            AgentWorkbenchOperation.Observe when observations is NotConnectedAgentObservationService =>
                AgentWorkbenchMessages.AgentSessionOnly,
            AgentWorkbenchOperation.Preview or AgentWorkbenchOperation.Apply or AgentWorkbenchOperation.Reject
                or AgentWorkbenchOperation.Rollback or AgentWorkbenchOperation.CompareAnalyze
                or AgentWorkbenchOperation.CompareRevisions or AgentWorkbenchOperation.Finish
                when proposals is NotConnectedAgentProposalService => AgentWorkbenchMessages.AgentSessionOnly,
            _ => null
        };

    private static bool IsAncestor(AgentWorkbenchSnapshot snapshot, string? target)
    {
        var seen = new HashSet<string>();
        var revision = snapshot.CurrentRevisionId;
        while (revision is not null && seen.Add(revision))
        {
            revision = snapshot.Revisions.FirstOrDefault(entry => entry.Id == revision)?.ParentId;
            if (revision is not null && revision == target)
            {
                return true;
            }
        }

        return false;
    }

    private static AgentWorkbenchOperationContext OwnerContext() =>
        new() { OperationId = Guid.NewGuid(), Caller = AgentWorkbenchCaller.Owner };

    /// <summary>Checks owner actions offered before a run exists.</summary>
    /// <param name="operation">The setup operation to check.</param>
    public bool IsVisible(AgentWorkbenchOperation operation) =>
        AgentWorkbenchOperationCatalog.IsAllowed(operation, AgentMode.Tune, AgentPoolMode.OriginalOnly, AgentWorkbenchCaller.Owner);

    /// <summary>Compares the Analyze run or compares the current revision against a historical one.</summary>
    /// <param name="snapshot">The snapshot of the run to compare.</param>
    /// <param name="historicalRevision">The historical revision identifier for a revision comparison.</param>
    /// <param name="token">Cancels the comparison.</param>
    public Task<string> CompareAsync(AgentWorkbenchSnapshot snapshot, string? historicalRevision, CancellationToken token = default)
    {
        var operation = CompareOperation(snapshot);
        return Dispatch(snapshot, operation, historicalRevision, async (runId, context) =>
        {
            if (operation == AgentWorkbenchOperation.CompareAnalyze)
            {
                var analysis = await proposals.CompareAnalyzeAsync(runId, token);
                if (analysis.Outcome != AgentWorkbenchOutcome.Succeeded)
                {
                    SetComparisons(snapshot.Run.RunId, []);
                }
                else if (analysis.Value is { } report)
                {
                    SetComparisons(snapshot.Run.RunId, MapAnalyze(report, id => RevisionLabel(id, KnownRevisionLabel(snapshot, id))));
                }

                return (analysis.Message, analysis.Outcome);
            }

            var result = await proposals.CompareRevisionsAsync(runId, Guid.Parse(snapshot.CurrentRevisionId!),
                Guid.Parse(historicalRevision!), context, token);
            if (result.Outcome == AgentWorkbenchOutcome.Succeeded)
            {
                var first = await runs.GetRevisionAsync(runId, Guid.Parse(snapshot.CurrentRevisionId!), token);
                var second = await runs.GetRevisionAsync(runId, Guid.Parse(historicalRevision!), token);
                if (first.Value is { } baseline && second.Value is { } candidate)
                {
                    var history = _runs.GetValueOrDefault(snapshot.Run.RunId)?.RevisionHistory;
                    string Label(AgentRunRevisionDetail detail) => RevisionLabel(detail.Lineage.RevisionId,
                        HistoryLabel(history, detail.Lineage.RevisionId), detail.Lineage.Label);
                    SetComparisons(snapshot.Run.RunId, [CompareDecks(baseline, candidate, Label(baseline), Label(candidate)) with
                    {
                        BracketEvidence = snapshot.Evidence.Where(evidence => evidence.ObservationTool == AgentObservationTool.Bracket
                            && (evidence.ObservedRevisionId == baseline.Lineage.RevisionId
                                || evidence.ObservedRevisionId == candidate.Lineage.RevisionId))
                            .Select(evidence => $"{evidence.ObservedRevisionLabel ?? "Revision not available"}: {AgentDisplayText.Format(evidence.Status)} ({AgentDisplayText.Format(evidence.Source)})"
                                + (evidence.IsProvisional ? " — Provisional" : "")).ToArray()
                    }]);
                }
                else
                {
                    SetComparisons(snapshot.Run.RunId, []);
                }
            }
            else
            {
                SetComparisons(snapshot.Run.RunId, []);
            }

            return await RecordObservationAsync(snapshot.Run.RunId, result, token);
        });
    }

    /// <summary>Runs an observation and records its evidence in the snapshot.</summary>
    /// <param name="request">The revision and tool to observe.</param>
    /// <param name="token">Cancels the observation.</param>
    public Task<string> ObserveAsync(AgentObserveRequest request, CancellationToken token = default) =>
        Dispatch(_runs[request.RunId.ToString()].Snapshot, AgentWorkbenchOperation.Observe, null,
            async (_, context) => await RecordObservationAsync(request.RunId.ToString(),
                await observations.ObserveAsync(request, context, token), token));

    /// <summary>Previews a change set and records the result for proposal actions.</summary>
    /// <param name="request">The run and proposed changes.</param>
    /// <param name="token">Cancels the preview.</param>
    public Task<string> PreviewAsync(AgentPreviewRequest request, CancellationToken token = default)
    {
        var key = request.RunId.ToString();
        return Dispatch(_runs[key].Snapshot, AgentWorkbenchOperation.Preview, null, async (_, context) =>
        {
            var result = await proposals.PreviewAsync(request, context, token);
            if (result.Outcome == AgentWorkbenchOutcome.Succeeded && result.Value is { } proposal
                && _runs.TryGetValue(key, out var current) && current.Status is { } status)
            {
                var additions = request.ChangeSet.Adds.Count == 0 ? null
                    : (await runs.GetRevisionAsync(request.RunId, proposal.CandidateRevisionId, token)).Value;
                var removals = request.ChangeSet.Removes.Count == 0 ? null
                    : (await runs.GetRevisionAsync(request.RunId, proposal.BaseRevisionId, token)).Value;
                var cards = (additions?.Decklist ?? []).Concat(removals?.Decklist ?? []).ToArray();
                UpdateRun(key, view => view with
                {
                    Proposal = proposal,
                    Changes = request.ChangeSet,
                    ProposalDeck = cards,
                    Snapshot = view.Snapshot with
                    {
                        Proposals = MapProposal(proposal, view.Status?.CurrentRevisionId ?? status.CurrentRevisionId, request.ChangeSet, cards,
                            id => RevisionLabel(id, HistoryLabel(view.RevisionHistory, id),
                                LineageLabel(additions, id) ?? LineageLabel(removals, id) ?? KnownRevisionLabel(view.Snapshot, id)))
                    }
                });
            }

            await RefreshAsync(key, result.Status, token);
            return (result.Message, result.Outcome);
        });
    }

    /// <summary>Applies the stored proposal if the run and evaluation allow acceptance.</summary>
    /// <param name="snapshot">The snapshot of the run containing the proposal.</param>
    /// <param name="token">Cancels proposal acceptance.</param>
    public Task<string> AcceptAsync(AgentWorkbenchSnapshot snapshot, CancellationToken token = default) =>
        Dispatch(snapshot, AgentWorkbenchOperation.Apply, null, async (runId, context) =>
        {
            var result = await proposals.ApplyAsync(runId, _runs[snapshot.Run.RunId].Proposal!.PreviewId, context, token);
            await RefreshProposalAsync(snapshot.Run.RunId, result, token);
            return (result.Message, result.Outcome);
        });

    /// <summary>Rejects the stored proposal after validating the owner rationale.</summary>
    /// <param name="snapshot">The snapshot of the run containing the proposal.</param>
    /// <param name="rationale">The owner’s reason for rejecting the proposal.</param>
    /// <param name="token">Cancels proposal rejection.</param>
    public Task<string> RejectAsync(AgentWorkbenchSnapshot snapshot, string rationale, CancellationToken token = default) =>
        Dispatch(snapshot, AgentWorkbenchOperation.Reject, null, async (runId, context) =>
        {
            var request = new AgentRejectRequest
            {
                RunId = runId,
                PreviewId = _runs[snapshot.Run.RunId].Proposal!.PreviewId,
                Rationale = rationale
            };
            if (request.Validate() is { } error)
            {
                return (error, AgentWorkbenchOutcome.MalformedInput);
            }

            var result = await proposals.RejectAsync(request, context, token);
            await RefreshProposalAsync(snapshot.Run.RunId, result, token);
            return (result.Message, result.Outcome);
        });

    /// <summary>Requests a rollback from the current revision to the selected historical revision.</summary>
    /// <param name="snapshot">The snapshot containing the expected current revision.</param>
    /// <param name="historicalRevision">The revision identifier to restore.</param>
    /// <param name="token">Cancels the rollback.</param>
    public Task<string> RollbackAsync(AgentWorkbenchSnapshot snapshot, string? historicalRevision, CancellationToken token = default) =>
        Dispatch(snapshot, AgentWorkbenchOperation.Rollback, historicalRevision, async (runId, context) =>
        {
            var result = await proposals.RollbackAsync(new()
            {
                RunId = runId,
                ExpectedCurrentRevisionId = Guid.Parse(snapshot.CurrentRevisionId!),
                TargetRevisionId = Guid.Parse(historicalRevision!)
            }, context, token);
            await LoadAsync(snapshot.Run.RunId, token, refresh: true);
            return (result.Message, result.Outcome);
        });

    /// <summary>Finishes the run and records the selected final revision.</summary>
    /// <param name="snapshot">The snapshot of the run to finish.</param>
    /// <param name="token">Cancels the finish operation.</param>
    public Task<string> FinishAsync(AgentWorkbenchSnapshot snapshot, CancellationToken token = default) =>
        Dispatch(snapshot, AgentWorkbenchOperation.Finish, null, async (runId, context) =>
        {
            var result = await proposals.FinishAsync(runId, context, token);
            await RefreshAsync(snapshot.Run.RunId, result.Status, token);
            if (result.Value is { IsFinalized: true } outcome)
            {
                UpdateRun(snapshot.Run.RunId, view => view with
                {
                    Snapshot = view.Snapshot with
                    {
                        SelectedFinalRevisionId = outcome.SelectedRevisionId,
                        StoppingReason = outcome.StoppingReason,
                        FinishEvidenceGaps = AgentRevisionExport.FormatFinishUncertainties(outcome.Uncertainties.Count)
                    },
                    FinishReadFailed = false
                });
            }

            return (result.Message, result.Outcome);
        });

    private async Task RefreshProposalAsync(string runId, AgentWorkbenchResult result, CancellationToken token)
    {
        if (result.Outcome == AgentWorkbenchOutcome.Succeeded)
        {
            UpdateRun(runId, view => view with
            {
                Proposal = null,
                Changes = null,
                ProposalDeck = null,
                Snapshot = view.Snapshot with { Proposals = [] }
            });
        }

        await LoadAsync(runId, token, refresh: true);
    }

    private async Task<(string Message, AgentWorkbenchOutcome Outcome)> RecordObservationAsync(string runId, AgentWorkbenchResult<AgentObservationResult> result,
        CancellationToken token)
    {
        if (!_runs.TryGetValue(runId, out var view))
        {
            return (result.Message, result.Outcome);
        }

        var snapshot = view.Snapshot;
        if (result.Value is { } observation)
        {
            var observedRevisionId = observation.RevisionId.ToString();
            var revisionLabel = snapshot.Revisions.FirstOrDefault(revision => revision.Id == observedRevisionId)?.Label
                ?? (snapshot.CurrentRevisionId == observedRevisionId ? snapshot.Run.CurrentRevisionLabel : null);
            var evidence = new AgentEvidenceItem(AgentDisplayText.Format(observation.Tool), observation.Provider, observation.RevisionId,
                observation.Status, observation.Freshness, observation.Completeness, observation.IsCached,
                observation.MeasuredAt, observation.IsProvisional)
            {
                ObservationTool = observation.Tool,
                ObservedRevisionLabel = string.IsNullOrWhiteSpace(revisionLabel) || Guid.TryParse(revisionLabel, out _)
                    ? null : revisionLabel
            };
            snapshot = snapshot with { Evidence = [.. snapshot.Evidence, evidence] };
        }

        _runs[runId] = view with
        {
            Snapshot = snapshot with
            {
                EvidenceFailure = result.Outcome == AgentWorkbenchOutcome.Succeeded ? null : result.Message
            }
        };
        await RefreshAsync(runId, result.Status, token);
        return (result.Message, result.Outcome);
    }

    private Task RefreshAsync(string runId, AgentRunStatusSummary? status, CancellationToken token)
    {
        if (!_runs.TryGetValue(runId, out var view))
        {
            return Task.CompletedTask;
        }

        if (status is null || status.CurrentRevisionId.ToString() != view.Snapshot.CurrentRevisionId
            || status.SelectedRevisionId != view.Snapshot.SelectedFinalRevisionId)
        {
            return LoadAsync(runId, token, refresh: true);
        }

        _runs[runId] = view with
        {
            Status = status,
            Snapshot = MapStatusSummary(view.Snapshot, status),
            RunOutTimes = ReadRunOutTimes(Guid.Parse(runId), status)
        };
        return Task.CompletedTask;
    }

    private static AgentWorkbenchSnapshot MapStatusSummary(AgentWorkbenchSnapshot snapshot, AgentRunStatusSummary status)
    {
        var budget = status.Budget;
        return snapshot with
        {
            Run = snapshot.Run with
            {
                State = AgentDisplayText.Format(status.State),
                RunState = Enum.IsDefined(status.State) ? status.State : null,
                Deadline = status.Deadline
            },
            SelectedFinalRevisionId = status.SelectedRevisionId,
            UnmetGoals = status.UnmetRequirements,
            EnabledFlags = status.EnabledFlags,
            UnverifiedGates = status.UnverifiedGates?.Select(MapGate).ToArray() ?? [],
            DurationLimit = budget.DurationLimit,
            DurationUsed = budget.DurationUsed,
            DurationRemaining = budget.DurationRemaining,
            Budget = [MapBudget("Observations", budget.Observations), MapBudget("Proposals", budget.Proposals),
                MapBudget("Accepted revisions", budget.AcceptedRevisions)]
        };
    }

    /// <summary>Returns the disconnected conversation response for the selected revision.</summary>
    /// <param name="snapshot">The run and current revision for the conversation.</param>
    /// <param name="message">The owner-entered message or suggestion.</param>
    public Task<AgentWorkbenchResult> SendMessageAsync(AgentWorkbenchSnapshot snapshot, string message) =>
        Task.FromResult(AgentWorkbenchResult.NotConnected(Guid.Empty, "Conversation is not connected to the agent."));

    /// <summary>Reads export data for a selected revision without changing the run.</summary>
    /// <param name="snapshot">The run containing the revision.</param>
    /// <param name="revisionId">The selected revision to read.</param>
    /// <param name="token">Cancels the revision read.</param>
    public async Task<AgentRevisionExport?> LoadRevisionExportAsync(AgentWorkbenchSnapshot snapshot,
        string revisionId, CancellationToken token)
    {
        if (revisionId == snapshot.CurrentRevisionId)
        {
            return AgentRevisionExport.FromSnapshot(snapshot);
        }

        if (snapshot.IsPreview)
        {
            return PreviewAgentWorkbenchData.FindRevision(snapshot, revisionId);
        }

        if (!Guid.TryParse(snapshot.Run.RunId, out var runId) || !Guid.TryParse(revisionId, out var revision))
        {
            return null;
        }

        var result = await runs.GetRevisionAsync(runId, revision, token);
        if (result.Value is not { } detail || detail.Lineage.RevisionId != revision)
        {
            return null;
        }

        var detailsById = detail.CardDetailState == AgentCardDetailState.Unreadable
            ? new Dictionary<Guid, AgentRunDeckEntry>()
            : detail.Decklist.DistinctBy(card => card.CardId).ToDictionary(card => card.CardId);
        var evaluation = detail.Evaluation;
        var isSelectedFinal = snapshot.SelectedFinalRevisionId == revision;
        var gates = (evaluation?.Gates.Select(MapGate) ?? [])
            .Concat(isSelectedFinal ? snapshot.UnverifiedGates : []).ToArray();
        var unmetGoals = (evaluation?.Goals.Where(goal => goal.MeetsBounds == false)
            .Select(goal => AgentRevisionExport.FormatUnmetGoal(goal.Goal.Kind, goal.Reason)) ?? [])
            .Concat(isSelectedFinal && snapshot.UnmetGoals is { } statusGoals
                ? statusGoals.Select(goal => AgentRevisionExport.FormatUnmetGoal(goal.Kind, goal.Reason)) : [])
            .Distinct().ToArray();
        var evidenceGaps = AgentRevisionExport.ExportEvidenceGaps(snapshot, revision.ToString(), gates, isSelectedFinal);
        return new()
        {
            RevisionId = revisionId,
            Deck = MapDeckRows(detail.Decklist, detailsById, _runs.GetValueOrDefault(runId.ToString())?.Constraints),
            CardDetailState = detail.CardDetailState,
            CategoryDataAvailable = detail.CategoryDataAvailable,
            Status = AgentRevisionExport.ExportStatus(gates, evaluation?.Decision == AgentEvaluationDecision.Rejected,
                isSelectedFinal, snapshot.StoppingReason, snapshot.UnmetGoals is not null && unmetGoals.Length == 0,
                isSelectedFinal && snapshot.UnverifiedGates.Count > 0, evidenceGaps),
            UnmetGoals = unmetGoals,
            EvidenceGaps = evidenceGaps,
            StoppingReason = isSelectedFinal ? snapshot.StoppingReason : evaluation?.StoppingReason
        };
    }

    private void SetComparisons(string runId, IReadOnlyList<AgentRevisionComparison> comparisons)
    {
        UpdateRun(runId, view => view with { Snapshot = view.Snapshot with { Comparisons = comparisons } });
    }

    private static AgentRevisionComparison CompareDecks(AgentRunRevisionDetail first, AgentRunRevisionDetail second,
        string firstLabel, string secondLabel)
    {
        var baseline = first.Decklist.Select(card => new AgentCardChange(card.Name ?? card.CardId.ToString(), card.Quantity, card.Zone)).ToArray();
        var candidate = second.Decklist.Select(card => new AgentCardChange(card.Name ?? card.CardId.ToString(), card.Quantity, card.Zone)).ToArray();
        var beforeGoals = first.Evaluation?.Goals ?? [];
        var afterGoals = second.Evaluation?.Goals ?? [];
        var gates = (first.Evaluation?.Gates ?? []).Select(gate => (Revision: firstLabel, Gate: gate))
            .Concat((second.Evaluation?.Gates ?? []).Select(gate => (Revision: secondLabel, Gate: gate))).ToArray();

        return Diff(firstLabel, secondLabel, baseline, candidate) with
        {
            Goals = afterGoals.Where(goal => goal.Measurement is not null).Select(goal => MapGoal(goal) with
            {
                Before = FormatGoalValue(beforeGoals.FirstOrDefault(before => before.GoalIndex == goal.GoalIndex)?.Measurement?.After)
            }).ToArray(),
            Legality = GateEvidence(gate => gate.ValidationReason is AgentDeckValidationReason.LegalityUnknown
                or AgentDeckValidationReason.BannedCard or AgentDeckValidationReason.ColorIdentity or AgentDeckValidationReason.ColorIdentityUnknown),
            RequiredPackages = GateEvidence(gate => gate.ValidationReason is AgentDeckValidationReason.RequiredPackage
                or AgentDeckValidationReason.RequiredPackageConditions),
            TradeOffs = second.Evaluation?.TradeOffs.Select(goal => goal.Reason).ToArray() ?? []
        };

        string[] GateEvidence(Func<AgentEvaluationGate, bool> matches) =>
            gates.Where(entry => matches(entry.Gate)).Select(entry =>
                $"{entry.Revision}: {AgentDisplayText.Format(MapGate(entry.Gate).Status)} — {entry.Gate.Reason}").ToArray();
    }

    private static IReadOnlyList<AgentRevisionComparison> MapAnalyze(AgentAnalyzeResult report, Func<Guid, string> label)
    {
        var versions = report.Ranking.SelectMany((group, index) =>
            group.VersionIds.Select(id => (Id: id, Group: index, group.Relation))).ToArray();
        return versions.Zip(versions.Skip(1), (first, second) =>
        {
            var firstLabel = label(first.Id);
            var secondLabel = label(second.Id);
            var comparison = report.ExactList.ContainsKey(first.Id) && report.ExactList.ContainsKey(second.Id)
                ? Diff(firstLabel, secondLabel, Cards(first.Id), Cards(second.Id))
                : new AgentRevisionComparison { First = firstLabel, Second = secondLabel, HasCardChanges = false };
            var violations = report.FailingVersions.Where(failure => failure.VersionId == first.Id || failure.VersionId == second.Id)
                .SelectMany(failure => failure.Violations.Concat(failure.Unknowns).Select(gate => (failure.VersionId, Gate: gate))).ToArray();
            return comparison with
            {
                Relation = first.Relation == AgentAnalyzeRankingRelation.Incomparable
                    || second.Relation == AgentAnalyzeRankingRelation.Incomparable ? AgentAnalyzeRankingRelation.Incomparable
                    : first.Group == second.Group ? first.Relation : null,
                Legality = violations.Where(item => item.Gate.ValidationReason is AgentDeckValidationReason.BannedCard
                    or AgentDeckValidationReason.LegalityUnknown).Select(item => $"{label(item.VersionId)}: {item.Gate.Reason}").ToArray(),
                RequiredPackages = violations.Where(item => item.Gate.ValidationReason is AgentDeckValidationReason.RequiredPackage
                    or AgentDeckValidationReason.RequiredPackageConditions).Select(item => $"{label(item.VersionId)}: {item.Gate.Reason}").ToArray(),
                TradeOffs = report.TradeOffs.Where(finding => finding.VersionId == first.Id || finding.VersionId == second.Id)
                    .Select(finding => finding.Reason).ToArray()
            };
        }).ToArray();

        AgentCardChange[] Cards(Guid id) => report.ExactList.GetValueOrDefault(id)?
            .Select(card => new AgentCardChange(card.Name ?? "Unknown card", card.Quantity, card.Zone)).ToArray() ?? [];
    }

    private static AgentRevisionComparison Diff(string first, string second, IReadOnlyList<AgentCardChange> before,
        IReadOnlyList<AgentCardChange> after) => new()
        {
            First = first,
            Second = second,
            Adds = Increases(before, after),
            Removes = Increases(after, before)
        };

    private static AgentCardChange[] Increases(IReadOnlyList<AgentCardChange> before, IReadOnlyList<AgentCardChange> after) =>
        after.GroupBy(card => (card.Name, card.Zone)).Select(group => new AgentCardChange(group.Key.Name,
            group.Sum(card => card.Quantity) - before.Where(card => card.Name == group.Key.Name && card.Zone == group.Key.Zone)
                .Sum(card => card.Quantity), group.Key.Zone)).Where(card => card.Quantity > 0).ToArray();

    private void UpdateRun(string runId, Func<RunView, RunView> update)
    {
        // Why: Refresh may remove a run before its operation completes.
        if (_runs.TryGetValue(runId, out var view))
        {
            _runs[runId] = update(view);
        }
    }

    private void RecordActivity(string runId, AgentActivityEntry entry, AgentActivityEntry? previous = null) =>
        UpdateRun(runId, view => view with
        {
            Snapshot = view.Snapshot with
            {
                Activity = [.. view.Snapshot.Activity.Where(item => !ReferenceEquals(item, previous)), entry]
            }
        });

    private Task<string> Dispatch(AgentWorkbenchSnapshot snapshot, AgentWorkbenchOperation operation,
        string? historicalRevision, Func<Guid, AgentWorkbenchOperationContext, Task<(string Message, AgentWorkbenchOutcome Outcome)>> execute)
    {
        var key = (snapshot.Run.RunId, operation);
        if (_pending.TryGetValue(key, out var pending))
        {
            return pending.Value;
        }

        if (!CanDispatch(snapshot, operation, historicalRevision))
        {
            return Task.FromResult(snapshot.IsPreview ? AgentWorkbenchMessages.NotConnected : "This action is unavailable.");
        }

        return _pending.GetOrAdd(key, _ => new Lazy<Task<string>>(ExecuteAsync)).Value;

        async Task<string> ExecuteAsync()
        {
            var entry = new AgentActivityEntry { Operation = AgentDisplayText.Format(operation), State = "Running", Time = timeProvider.GetUtcNow() };
            RecordActivity(key.Item1, entry);
            try
            {
                var (message, outcome) = await execute(Guid.Parse(snapshot.Run.RunId), OwnerContext());
                var state = outcome switch
                {
                    AgentWorkbenchOutcome.Succeeded => "Completed",
                    AgentWorkbenchOutcome.Cancelled => "Cancelled",
                    AgentWorkbenchOutcome.TimedOut => "Timed out",
                    _ => "Failed"
                };
                RecordActivity(key.Item1, entry with { State = state, Outcome = message }, entry);
                return message;
            }
            catch (OperationCanceledException)
            {
                const string message = "The operation was cancelled.";
                RecordActivity(key.Item1, entry with { State = "Cancelled", Outcome = message }, entry);
                return message;
            }
            catch
            {
                RecordActivity(key.Item1, entry with { State = "Failed" }, entry);
                throw;
            }
            finally
            {
                _pending.TryRemove(key, out _);
            }
        }
    }
}
