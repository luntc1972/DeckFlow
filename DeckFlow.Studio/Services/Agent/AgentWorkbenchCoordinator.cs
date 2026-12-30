using System.Collections.Concurrent;
using System.Text.RegularExpressions;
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

    private readonly ConcurrentDictionary<string, PendingDecision> _decisions = new();

    private readonly Dictionary<string, AgentCliFailure> _loadFailures = [];
    private long _latestLoad;

    private sealed class EmptySubscription : IDisposable
    {
        internal static readonly EmptySubscription Instance = new();

        public void Dispose()
        {
        }
    }

    private sealed record PendingDecision(AgentWorkbenchOperation Operation, AgentProposalViewToken View,
        string? Rationale, Task<AgentWorkbenchResult> Task);

    private const string DecisionInFlight = "Another decision for this run is still running.";
    private const string InvalidDecisionIdentity = "Studio cannot identify this proposal. Load the run again.";

    private sealed record RunView(
        AgentWorkbenchSnapshot Snapshot,
        IReadOnlyList<AgentProposalSource> ProposalSources,
        AgentRunStatusSummary? Status = null,
        IReadOnlyList<AgentRunRevisionLineageEntry>? RevisionHistory = null,
        string? HistoryFailure = null,
        string? DetailFailure = null,
        (DateTimeOffset? Observations, DateTimeOffset? Proposals, DateTimeOffset? AcceptedRevisions) RunOutTimes = default,
        AgentConstraints? Constraints = null,
        bool FinishReadFailed = false,
        int? HistoryMark = null);

    /// <summary>Whether the run library is showing sample runs.</summary>
    public bool IsPreviewLibrary { get; private set; }

    /// <summary>The failure of the most recently requested load, if that load failed.</summary>
    public AgentCliFailure? LastLoadFailure { get; private set; }

    /// <summary>Returns the failure of the most recent load started for the specified run.</summary>
    /// <param name="runId">The identifier of the run to look up.</param>
    public AgentCliFailure? GetLoadFailure(string runId)
    {
        var key = RunKey(runId);
        lock (_loadFailures)
        {
            return _loadFailures.GetValueOrDefault(key);
        }
    }

    /// <summary>Returns the history and revision detail failure sentences for the specified run.</summary>
    internal (string? History, string? Detail) GetRevisionFailures(string runId)
    {
        var key = RunKey(runId);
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
    public IDisposable SubscribeRunningCommandEnded(string runId, Action<AgentCliInFlightCall> onEnded) =>
        Guid.TryParse(runId, out var id) ? inFlight.SubscribeCompleted(id, onEnded) : EmptySubscription.Instance;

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
        var key = RunKey(runId, out var id);
        var load = BeginLoad();

        return (await ReadRunAsync(key, id, cancellationToken,
            () => LoadRunAsync(runId, key, id, load, cancellationToken, refresh))).Snapshot;
    }

    internal async Task<bool> ReloadStatusAsync(string runId, CancellationToken token)
    {
        var key = RunKey(runId, out var id);
        var load = BeginLoad();

        return (await ReadRunAsync(key, id, token,
            () => LoadRunAsync(runId, key, id, load, token, refresh: true, keepEntry: true))).ProposalsRead;
    }

    private async Task<T> ReadRunAsync<T>(string key, Guid id, CancellationToken token,
        Func<Task<T>> read, bool resetFailure = true)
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
            if (resetFailure)
            {
                ResetRunFailure(key);
            }

            return await read();
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<(AgentWorkbenchSnapshot? Snapshot, bool ProposalsRead)> LoadRunAsync(
        string runId, string key, Guid id, long load, CancellationToken cancellationToken, bool refresh,
        (AgentPreviewId Id, AgentStoredProposalStatus? Status)? decision = null, bool keepEntry = false)
    {
        if (refresh && !_runs.ContainsKey(id == Guid.Empty ? runId : key))
        {
            return (null, false);
        }

        if (id == Guid.Empty)
        {
            await ListRunsAsync(cancellationToken);
            return (IsPreviewLibrary ? LoadPreview(runId) : null, false);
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

            if (keepEntry || decision is not null)
            {
                return await RefreshProposalsUnderGateAsync(key, id, cancellationToken, decision);
            }

            if (readStatus.IsStale(id, AgentRunService.StatusKind) && _runs.TryGetValue(key, out var previous))
            {
                return (previous.Snapshot, false);
            }

            _runs.TryRemove(key, out _);
            return (null, false);
        }

        if (refresh && !_runs.ContainsKey(key))
        {
            return (null, false);
        }

        if ((keepEntry || decision is not null)
            && (result.Outcome == AgentWorkbenchOutcome.NotConnected || result.Value is null))
        {
            return await RefreshProposalsUnderGateAsync(key, id, cancellationToken, decision);
        }

        if (result.Outcome == AgentWorkbenchOutcome.NotConnected)
        {
            return (LoadPreview(runId), false);
        }

        if (result.Value is not { } status)
        {
            _runs.TryRemove(key, out _);
            return (null, false);
        }

        return await LoadStatusAsync(key, status, cancellationToken, refresh, decision, retryFinish: keepEntry);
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
        _runs[runId] = new(snapshot, []);
        return snapshot;
    }

    /// <summary>Returns the most recent in-memory snapshot for the specified run.</summary>
    /// <param name="runId">The identifier of the run to look up.</param>
    public AgentWorkbenchSnapshot? GetSnapshot(string runId) =>
        _runs.GetValueOrDefault(RunKey(runId))?.Snapshot;

    /// <summary>Clears the decision refusal shown for the specified run.</summary>
    /// <param name="runId">The identifier of the run to update.</param>
    public void ClearDecisionRefusal(string runId) =>
        UpdateRun(RunKey(runId), view => view.Snapshot.DecisionRefusal is null
            ? view : view with { Snapshot = view.Snapshot with { DecisionRefusal = null } });

    internal AgentProposalSource? GetProposalSource(string runId, string previewId) =>
        _runs.GetValueOrDefault(RunKey(runId))?.ProposalSources
            .FirstOrDefault(source => source.Preview.PreviewId.Value == previewId);

    private static string RunKey(string runId) => RunKey(runId, out _);

    private static string RunKey(string runId, out Guid id) =>
        Guid.TryParse(runId, out id) ? id.ToString() : runId;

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

    private async Task<(AgentWorkbenchSnapshot? Snapshot, bool ProposalsRead)> LoadStatusAsync(
        string runId, AgentRunStatus status, CancellationToken token, bool refresh,
        (AgentPreviewId Id, AgentStoredProposalStatus? Status)? decision, bool retryFinish)
    {
        var previous = _runs.GetValueOrDefault(runId);
        if (refresh && previous is null)
        {
            return (null, false);
        }

        var current = status.Status.CurrentRevisionId;
        var selected = status.Status.SelectedRevisionId;
        var summary = _library.GetValueOrDefault(runId);
        var snapshot = new AgentWorkbenchSnapshot(false,
            new(runId, string.Empty, [], status.Mode, string.Empty, 0, DeckLegality.CommanderDeckSize,
                AgentDisplayText.Format(status.Status.State), AgentDisplayText.Format(status.KnowledgeSource), AutonomyLabel, status.Pool),
            [], [], [], [], [], [], [])
        {
            GoldfishNotApplicable = !status.Goldfish.IsValid
        };
        var basis = new RunView(MapStatusSummary(snapshot, status.Status), [], status.Status, Constraints: status.Constraints);
        var revision = (await ReadRevisionViewAsync(status.RunId, current, selected, previous, token,
            keepFailedFinish: refresh && !retryFinish))!;
        // A status response may identify a deck snapshot from a different revision.
        var statusDeck = status.DecklistRevisionId == current ? status.Decklist : null;
        var revisionView = WithRevision(basis, revision, current, selected, statusDeck);
        snapshot = revisionView.Snapshot;

        var proposalRead = await ReadProposalsAsync(runId, status.RunId, token);
        var runOutTimes = ReadRunOutTimes(status.RunId, status.Status);
        var settings = _readCache is not null
            && _readCache.TryGet<AgentRunSpec>(status.RunId, AgentRunService.SettingsKind, out var spec, out _)
            ? spec : null;
        var commandZone = snapshot.Deck.Where(card => card.Zone == AgentZone.CommandZone);
        var commanders = summary?.Commanders ?? (settings?.Commanders is { Count: > 0 } slots
            ? slots.OrderBy(commander => commander.Slot)
                .Join(commandZone, commander => (Guid?)commander.CardId, card => card.CardId, (_, card) => card.Name)
                .ToArray()
            : commandZone.Select(card => card.Name).ToArray());
        var startedAt = settings?.Authorization.Budget.StartedAt ?? default;
        snapshot = snapshot with
        {
            Run = snapshot.Run with
            {
                DisplayName = summary?.DisplayName ?? AgentRunDisplayName.Format(status.RunId, commanders, status.Mode,
                    startedAt == default ? null : startedAt, timeProvider.LocalTimeZone),
                Commanders = commanders
            }
        };

        if (!refresh && !_runs.ContainsKey(runId))
        {
            var initial = Compose(null);
            if (_runs.TryAdd(runId, initial))
            {
                return (initial.Snapshot, proposalRead.Status == AgentRunReadStatus.Ok);
            }
        }

        var committed = UpdateRun(runId, Compose);
        return (committed?.Snapshot, committed is not null && proposalRead.Status == AgentRunReadStatus.Ok);

        RunView Compose(RunView? latest)
        {
            var sources = MergeProposalRead(latest?.ProposalSources ?? [], proposalRead, decision);
            var latestSnapshot = latest?.Snapshot;
            var keepFinish = selected is not null && latestSnapshot?.SelectedFinalRevisionId == selected
                && (!latest!.FinishReadFailed || (refresh && !retryFinish));
            var updated = snapshot with
            {
                StoppingReason = keepFinish ? latestSnapshot!.StoppingReason
                    : snapshot.StoppingReason ?? (selected is null && latestSnapshot?.SelectedFinalRevisionId is null
                        ? latestSnapshot?.StoppingReason : null),
                FinishEvidenceGaps = keepFinish ? latestSnapshot!.FinishEvidenceGaps : snapshot.FinishEvidenceGaps,
                Evidence = latestSnapshot?.Evidence ?? [],
                EvidenceFailure = latestSnapshot?.EvidenceFailure,
                Activity = latestSnapshot?.Activity ?? [],
                DecisionRefusal = latestSnapshot?.DecisionRefusal,
                Comparisons = latestSnapshot?.Comparisons ?? []
            };
            var loaded = revisionView with
            {
                Snapshot = updated,
                RunOutTimes = runOutTimes,
                FinishReadFailed = keepFinish ? latest!.FinishReadFailed : revisionView.FinishReadFailed
            };
            return WithProposals(loaded, sources, revision.Detail.Value, previous: latestSnapshot);
        }
    }

    private sealed record RevisionRead(
        AgentWorkbenchResult<IReadOnlyList<AgentRunRevisionLineageEntry>> History,
        AgentWorkbenchResult<AgentRunRevisionDetail> Detail,
        AgentEvaluationStoppingReason? FinishReason, IReadOnlyList<string> FinishGaps, bool FinishReadFailed);

    private async Task<RevisionRead?> ReadRevisionViewAsync(
        Guid runId, Guid current, Guid? selected, RunView? previous, CancellationToken token,
        bool keepFailedFinish, bool requireFresh = false)
    {
        var history = await runs.GetRevisionHistoryAsync(runId, token);
        if (requireFresh && (history.Value is null || readStatus.IsStale(runId, AgentRunService.HistoryKind)))
        {
            return null;
        }

        var detail = await runs.GetRevisionAsync(runId, current, token);
        if (requireFresh && (detail.Value?.Lineage.RevisionId != current
            || readStatus.IsStale(runId, AgentRunService.RevisionKind(current))))
        {
            return null;
        }

        AgentEvaluationStoppingReason? finishReason = null;
        IReadOnlyList<string> finishGaps = [];
        var finishReadFailed = false;
        if (selected is { } selectedId)
        {
            if (previous?.Snapshot.SelectedFinalRevisionId == selectedId && (keepFailedFinish || !previous.FinishReadFailed))
            {
                finishReason = previous.Snapshot.StoppingReason;
                finishGaps = previous.Snapshot.FinishEvidenceGaps;
                finishReadFailed = previous.FinishReadFailed;
            }
            else
            {
                var outcome = await ReadFinishOutcomeAsync(runId, selectedId, token);
                finishReason = outcome?.StoppingReason;
                finishReadFailed = outcome is null;
                finishGaps = outcome is null
                    ? [AgentRevisionExport.UnreadableFinishEvidence]
                    : AgentRevisionExport.FormatFinishUncertainties(outcome.Uncertainties.Count);
            }
        }

        return new(history, detail, finishReason, finishGaps, finishReadFailed);
    }

    private static RunView WithRevision(RunView basis, RevisionRead read, Guid current, Guid? selected,
        IReadOnlyList<AgentRunDeckEntry>? statusDeck = null)
    {
        var history = read.History;
        var revisionDetail = read.Detail.Value;
        var currentDetail = revisionDetail?.Lineage.RevisionId == current ? revisionDetail : null;
        var deck = statusDeck ?? currentDetail?.Decklist;
        var detailState = currentDetail?.CardDetailState ?? AgentCardDetailState.Unreadable;
        var cards = MapDeckRows(deck ?? [], DetailsById(detailState, currentDetail), basis.Constraints);
        var evaluation = currentDetail?.Evaluation;
        string Label(Guid id) => RevisionLabel(id, HistoryLabel(history.Value, id), LineageLabel(revisionDetail, id));
        var snapshot = basis.Snapshot;
        return basis with
        {
            Snapshot = snapshot with
            {
                Run = snapshot.Run with { CurrentRevisionLabel = Label(current), CardCount = cards.Sum(card => card.Quantity) },
                Deck = cards,
                Gates = AgentProposalViewMapper.EvaluationGates(evaluation?.Gates).Select(AgentProposalViewMapper.MapGate).ToArray(),
                Goals = AgentProposalViewMapper.EvaluationGoals(evaluation?.Goals).Select(AgentProposalViewMapper.MapGoal).ToArray(),
                Revisions = history.Value?.Select(revision => new AgentRevisionEntry(revision.RevisionId.ToString(),
                    Label(revision.RevisionId), revision.ParentRevisionId?.ToString(), revision.CreatedAt)).ToArray() ?? [],
                CurrentRevisionId = current.ToString(),
                HasCurrentDeck = deck is not null,
                CardDetailState = detailState,
                CategoryDataAvailable = currentDetail?.CategoryDataAvailable ?? false,
                CurrentRevisionStatus = evaluation?.Decision == AgentEvaluationDecision.Rejected
                    ? AgentDisplayStatus.Fail : AgentDisplayStatus.Unknown,
                SelectedFinalRevisionId = selected,
                StoppingReason = selected is not null ? read.FinishReason
                    : evaluation?.StoppingReason ?? (snapshot.SelectedFinalRevisionId is null ? snapshot.StoppingReason : null),
                FinishEvidenceGaps = read.FinishGaps
            },
            RevisionHistory = history.Value,
            HistoryFailure = history.Value is null ? history.Message : null,
            DetailFailure = revisionDetail is null ? read.Detail.Message : null,
            FinishReadFailed = read.FinishReadFailed
        };
    }

    private sealed record ProposalRead(AgentRunReadStatus Status, IReadOnlyList<AgentProposalSource> Sources,
        IReadOnlyList<AgentProposalSource> BeforeRead);

    private Task<ProposalRead> ReadProposalsAsync(string key, Guid runId, CancellationToken token)
    {
        var before = _runs.GetValueOrDefault(key)?.ProposalSources ?? [];
        return Task.Run(() =>
        {
            var stored = storeReader.ReadProposals(runId);
            if (stored.Status != AgentRunReadStatus.Ok || stored.Value is not { Count: > 0 } proposals)
            {
                return new ProposalRead(stored.Status, [], before);
            }

            var names = storeReader.ReadCardNames(runId);
            if (names.Status != AgentRunReadStatus.Ok || names.Value is not { } cardNames)
            {
                return new ProposalRead(names.Status, [], before);
            }

            var sources = proposals.Select(proposal => AgentProposalSource.FromStored(proposal, cardNames)).ToArray();
            return sources.Any(source => source.Preview.PreviewId.Value is null)
                ? new ProposalRead(AgentRunReadStatus.Unreadable, [], before)
                : new ProposalRead(AgentRunReadStatus.Ok, sources, before);
        }, token);
    }

    internal async Task<bool> RefreshStoredProposalsAsync(string runId, CancellationToken token)
    {
        var key = RunKey(runId, out var id);
        if (id == Guid.Empty)
        {
            return false;
        }

        return await ReadRunAsync(key, id, token, async () =>
        {
            if (!_runs.TryGetValue(key, out var previous) || previous.Status is null)
            {
                return false;
            }

            var read = await Task.Run(() => storeReader.ReadRun(id), token);
            if (read.Status != AgentRunReadStatus.Ok || read.Value is not { } state)
            {
                return false;
            }

            var current = state.CurrentRevisionId;
            var selected = state.Finalization?.SelectedRevisionId;
            // Capture the mark before history so a later decision still triggers another read.
            var historyMark = (state.Decisions ?? []).Count(decision => decision is { Operation: AgentOperation.Apply or AgentOperation.Rollback });
            var shown = previous.Snapshot;
            if (current.ToString() == shown.CurrentRevisionId && selected == shown.SelectedFinalRevisionId
                && previous.HistoryMark == historyMark)
            {
                return (await RefreshProposalsUnderGateAsync(key, id, token)).ProposalsRead;
            }

            var revision = await ReadRevisionViewAsync(id, current, selected, previous, token,
                keepFailedFinish: true, requireFresh: true);
            if (revision is null)
            {
                return false;
            }

            var proposals = await ReadProposalsAsync(key, id, token);
            if (proposals.Status != AgentRunReadStatus.Ok)
            {
                return false;
            }

            token.ThrowIfCancellationRequested();
            return UpdateRun(key, latest =>
            {
                var refreshed = WithRevision(latest, revision, current, selected) with { HistoryMark = historyMark };
                if (selected is not null && latest.Status is { } status)
                {
                    refreshed = refreshed with
                    {
                        Snapshot = refreshed.Snapshot with
                        {
                            Run = refreshed.Snapshot.Run with
                            {
                                State = AgentDisplayText.Format(AgentWorkbenchRunState.Finalized),
                                RunState = AgentWorkbenchRunState.Finalized
                            }
                        },
                        Status = status with { State = AgentWorkbenchRunState.Finalized }
                    };
                }

                return WithProposals(refreshed, MergeProposalRead(latest.ProposalSources, proposals, null), revision.Detail.Value);
            }) is not null;
        }, resetFailure: false);
    }

    private async Task<(AgentWorkbenchSnapshot? Snapshot, bool ProposalsRead)> RefreshProposalsUnderGateAsync(
        string key, Guid id, CancellationToken token,
        (AgentPreviewId Id, AgentStoredProposalStatus? Status)? decision = null)
    {
        if (!_runs.ContainsKey(key))
        {
            return (null, false);
        }

        var read = await ReadProposalsAsync(key, id, token);
        if (read.Status != AgentRunReadStatus.Ok && decision?.Status is null)
        {
            return (GetSnapshot(key), false);
        }

        var committed = UpdateRun(key, view => WithProposals(view, MergeProposalRead(view.ProposalSources, read, decision)));
        return (committed?.Snapshot, committed is not null && read.Status == AgentRunReadStatus.Ok);
    }

    private static IReadOnlyList<AgentProposalSource> MergeProposalRead(IReadOnlyList<AgentProposalSource> latest,
        ProposalRead read, (AgentPreviewId Id, AgentStoredProposalStatus? Status)? decision)
    {
        if (read.Status == AgentRunReadStatus.Ok)
        {
            // A decision made during the read is newer than an undecided status captured by the reader.
            var merged = read.Sources.Select(source => source.Status is AgentStoredProposalStatus.Pending or AgentStoredProposalStatus.Superseded
                ? latest.FirstOrDefault(previous => previous.Preview.PreviewId == source.Preview.PreviewId
                    && previous.Status is AgentStoredProposalStatus.Applied or AgentStoredProposalStatus.Rejected
                    && !read.BeforeRead.Any(before => ReferenceEquals(before, previous))) ?? source
                : source);
            return [.. merged, .. latest.Where(source => source.BlobHash is null
                && !read.BeforeRead.Any(before => ReferenceEquals(before, source))
                && !read.Sources.Any(stored => stored.Preview.PreviewId == source.Preview.PreviewId))];
        }

        if (decision is not { } decided || decided.Status is not { } status)
        {
            return latest;
        }

        return read.Status == AgentRunReadStatus.NotFound
            ? latest.Where(source => source.Preview.PreviewId != decided.Id).ToArray()
            : latest.Select(source => source.Preview.PreviewId == decided.Id ? source with { Status = status } : source).ToArray();
    }

    private static RunView WithProposals(RunView view, IReadOnlyList<AgentProposalSource> sources,
        AgentRunRevisionDetail? detail = null, AgentRunRevisionDetail? otherDetail = null,
        AgentWorkbenchSnapshot? previous = null)
    {
        var snapshot = view.Snapshot;
        var prior = previous ?? snapshot;
        Guid.TryParse(snapshot.CurrentRevisionId, out var current);

        string Label(Guid id)
        {
            var revisionId = id.ToString();
            var shown = prior.Proposals.FirstOrDefault(proposal =>
                proposal.BaseRevisionId == revisionId || proposal.CandidateRevisionId == revisionId);
            return RevisionLabel(id, HistoryLabel(view.RevisionHistory, id),
                LineageLabel(detail, id) ?? LineageLabel(otherDetail, id) ?? KnownRevisionLabel(prior, id)
                ?? (shown?.BaseRevisionId == revisionId ? shown.BaseRevisionLabel : shown?.CandidateRevisionLabel)
                ?? KnownRevisionLabel(snapshot, id));
        }

        var round = AgentProposalRound.Build(sources, snapshot.Run.Mode, current, Label);
        var projected = sources.Select(source =>
        {
            var proposal = AgentProposalViewMapper.MapProposal(source, current, Label);
            return proposal with
            {
                IsInRound = round.PreviewIds.Contains(source.Preview.PreviewId),
                SupersededByLabel = round.SupersededByLabels.GetValueOrDefault(source.Preview.PreviewId)
            };
        }).ToArray();
        return view with
        {
            ProposalSources = sources,
            Snapshot = snapshot with
            {
                Proposals = projected,
                LastDecision = round.LastDecision
            }
        };
    }

    private static Dictionary<Guid, AgentRunDeckEntry> DetailsById(
        AgentCardDetailState detailState, AgentRunRevisionDetail? detail) =>
        detailState == AgentCardDetailState.Unreadable
            ? new Dictionary<Guid, AgentRunDeckEntry>()
            : detail!.Decklist.DistinctBy(card => card.CardId).ToDictionary(card => card.CardId);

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
        snapshot?.Revisions?.FirstOrDefault(revision => revision?.Id == id.ToString())?.Label
        ?? (snapshot is not null && snapshot.CurrentRevisionId == id.ToString() ? snapshot.Run.CurrentRevisionLabel : null);

    private static AgentBudgetCounter MapBudget(string label, AgentBudgetCounterSnapshot budget) =>
        new(label, budget.Used, budget.Limit, budget.Remaining, budget.Exhausted);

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
        => operation is AgentWorkbenchOperation.Apply or AgentWorkbenchOperation.Reject
            ? IsDecisionEnabled(snapshot, operation, GetLimitState(snapshot))
            : !_pending.ContainsKey((snapshot.Run.RunId, operation)) && CanDispatch(snapshot, operation, historicalRevision);

    internal bool IsEnabledForRender(AgentWorkbenchSnapshot snapshot, AgentWorkbenchOperation operation,
        AgentRunLimitState? limit, string? historicalRevision = null) =>
        operation is AgentWorkbenchOperation.Apply or AgentWorkbenchOperation.Reject
            ? IsDecisionEnabled(snapshot, operation, limit)
            : !_pending.ContainsKey((snapshot.Run.RunId, operation))
                && CanDispatch(snapshot, operation, historicalRevision, _runs.GetValueOrDefault(snapshot.Run.RunId), limit);

    private bool IsDecisionEnabled(AgentWorkbenchSnapshot snapshot, AgentWorkbenchOperation operation, AgentRunLimitState? limit) =>
        snapshot.Proposals?.Any(proposal =>
        {
            if (proposal is null)
            {
                return false;
            }

            var (accept, reject) = GetDecisionAvailability(snapshot, proposal, limit, decisionRunning: false);
            return operation == AgentWorkbenchOperation.Apply ? accept.Enabled : reject.Enabled;
        }) == true;

    internal ((bool Visible, AgentAcceptBlock? Block, bool Enabled) Accept,
        (bool Visible, AgentAcceptBlock? Block, bool Enabled) Reject) GetDecisionAvailability(
        AgentWorkbenchSnapshot snapshot, AgentWorkbenchProposal proposal, AgentRunLimitState? limit, bool decisionRunning = false)
    {
        if (snapshot.Run.Mode == AgentMode.Analyze || proposal.Status != AgentStoredProposalStatus.Pending)
        {
            return default;
        }

        const AgentWorkbenchOperation apply = AgentWorkbenchOperation.Apply;
        const AgentWorkbenchOperation reject = AgentWorkbenchOperation.Reject;
        var acceptVisible = IsVisible(snapshot, apply);
        var rejectVisible = IsVisible(snapshot, reject);
        if (!acceptVisible && !rejectVisible)
        {
            return default;
        }

        var runId = snapshot.Run.RunId;
        var view = _runs.GetValueOrDefault(runId);
        var inFlight = decisionRunning || _decisions.ContainsKey(runId);
        var acceptBlock = acceptVisible
            ? proposal.EvaluationCountsBlock ?? RunBlock(apply) ?? proposal.AcceptancePolicyBlock
            : null;
        var rejectBlock = rejectVisible ? RunBlock(reject) : null;
        return ((acceptVisible, acceptBlock, acceptVisible && acceptBlock is null),
            (rejectVisible, rejectBlock, rejectVisible && rejectBlock is null));

        AgentAcceptBlock? RunBlock(AgentWorkbenchOperation operation)
        {
            var reason = DecisionRunBlock(snapshot, operation, view, limit)
                ?? (inFlight ? DecisionInFlight : null)
                ?? (GetViewToken(snapshot, proposal) is null ? InvalidDecisionIdentity : null);
            return reason is null ? null : new(reason, []);
        }
    }

    private string? DecisionRunBlock(AgentWorkbenchSnapshot snapshot, AgentWorkbenchOperation operation,
        RunView? view, AgentRunLimitState? limit) =>
        (limit?.RunState == AgentWorkbenchRunState.Finalized ? "This run is already finished." : limit?.GetReason(operation))
        ?? (snapshot.IsPreview ? "Not connected to the agent" : GetOperationUnavailableReason(snapshot, operation, limit))
        ?? (view?.Status is null || limit is null ? "The run changed or is not loaded. Refresh the page data." : null);

    private static AgentProposalViewToken? GetViewToken(AgentWorkbenchSnapshot snapshot, AgentWorkbenchProposal proposal) =>
        AgentPreviewId.TryParse(proposal.PreviewId, out var previewId)
        && Guid.TryParse(snapshot.CurrentRevisionId, out var revisionId) && revisionId != Guid.Empty
            ? new(previewId, proposal.BlobHash, revisionId) : null;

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
                or AgentWorkbenchOperation.Rollback or AgentWorkbenchOperation.Import or AgentWorkbenchOperation.CompareAnalyze
                or AgentWorkbenchOperation.CompareRevisions or AgentWorkbenchOperation.Finish
                when proposals is IAgentOperationSupport support && !support.Supports(operation) =>
                AgentWorkbenchMessages.AgentSessionOnly,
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
                && _runs.TryGetValue(key, out var current) && current.Status is not null)
            {
                var additions = request.ChangeSet.Adds.Count == 0 ? null
                    : (await runs.GetRevisionAsync(request.RunId, proposal.CandidateRevisionId, token)).Value;
                var removals = request.ChangeSet.Removes.Count == 0 ? null
                    : (await runs.GetRevisionAsync(request.RunId, proposal.BaseRevisionId, token)).Value;
                var names = (additions?.Decklist ?? []).Concat(removals?.Decklist ?? [])
                    .DistinctBy(card => card.CardId).ToDictionary(card => card.CardId, card => card.Name ?? card.CardId.ToString());
                var source = new AgentProposalSource(proposal, request.ChangeSet, names, null, AgentStoredProposalStatus.Pending, null);
                UpdateRun(key, view =>
                {
                    var sources = view.ProposalSources.ToList();
                    var index = sources.FindIndex(existing => existing.Preview.PreviewId == proposal.PreviewId);
                    if (index >= 0)
                    {
                        // A cached preview can have already been decided.
                        if (sources[index].Status != AgentStoredProposalStatus.Pending)
                        {
                            return view;
                        }

                        sources[index] = source;
                    }
                    else
                    {
                        sources.Add(source);
                    }

                    return WithProposals(view, sources, additions, removals);
                });
            }

            await RefreshAsync(key, result.Status, token);
            return (result.Message, result.Outcome);
        });
    }

    /// <summary>Applies the stored proposal if the run and evaluation allow acceptance.</summary>
    /// <param name="snapshot">The snapshot of the run containing the proposal.</param>
    /// <param name="proposal">The proposal shown to the owner.</param>
    /// <param name="token">Cancels proposal acceptance.</param>
    public Task<AgentWorkbenchResult> AcceptAsync(AgentWorkbenchSnapshot snapshot, AgentWorkbenchProposal proposal,
        CancellationToken token = default) =>
        DispatchDecision(snapshot, proposal, AgentWorkbenchOperation.Apply, null, token);

    /// <summary>Rejects the shown proposal after validating the owner rationale.</summary>
    /// <param name="snapshot">The snapshot shown to the owner.</param>
    /// <param name="proposal">The proposal shown to the owner.</param>
    /// <param name="rationale">The owner’s reason for rejecting the proposal.</param>
    /// <param name="token">Cancels proposal rejection.</param>
    public Task<AgentWorkbenchResult> RejectAsync(AgentWorkbenchSnapshot snapshot, AgentWorkbenchProposal proposal,
        string rationale, CancellationToken token = default) =>
        DispatchDecision(snapshot, proposal, AgentWorkbenchOperation.Reject, rationale, token);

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

    private async Task<bool> RefreshProposalAsync(string runId, AgentPreviewId id, AgentStoredProposalStatus decidedStatus,
        AgentWorkbenchResult result, CancellationToken token)
    {
        var key = RunKey(runId, out var runGuid);
        var load = BeginLoad();
        AgentStoredProposalStatus? status = result.Outcome == AgentWorkbenchOutcome.Succeeded ? decidedStatus : null;
        if (status is { } decided)
        {
            UpdateRun(key, view => WithProposals(view, view.ProposalSources
                .Select(source => source.Preview.PreviewId == id ? source with { Status = decided } : source).ToArray()));
        }

        return (await ReadRunAsync(key, runGuid, token,
            () => LoadRunAsync(runId, key, runGuid, load, token, refresh: true, decision: (id, status)))).ProposalsRead;
    }

    private async Task<(string Message, AgentWorkbenchOutcome Outcome)> RecordObservationAsync(string runId, AgentWorkbenchResult<AgentObservationResult> result,
        CancellationToken token)
    {
        if (!_runs.TryGetValue(runId, out var view))
        {
            return (result.Message, result.Outcome);
        }

        AgentEvidenceItem? evidence = null;
        if (result.Value is { } observation)
        {
            var revisionLabel = KnownRevisionLabel(view.Snapshot, observation.RevisionId);
            evidence = new AgentEvidenceItem(AgentDisplayText.Format(observation.Tool), observation.Provider, observation.RevisionId,
                observation.Status, observation.Freshness, observation.Completeness, observation.IsCached,
                observation.MeasuredAt, observation.IsProvisional)
            {
                ObservationTool = observation.Tool,
                ObservedRevisionLabel = string.IsNullOrWhiteSpace(revisionLabel) || Guid.TryParse(revisionLabel, out _)
                    ? null : revisionLabel
            };
        }

        UpdateRun(runId, latest => latest with
        {
            Snapshot = latest.Snapshot with
            {
                Evidence = evidence is null ? latest.Snapshot.Evidence : [.. latest.Snapshot.Evidence, evidence],
                EvidenceFailure = result.Outcome == AgentWorkbenchOutcome.Succeeded ? null : result.Message
            }
        });
        await RefreshAsync(runId, result.Status, token);
        return (result.Message, result.Outcome);
    }

    private Task RefreshAsync(string runId, AgentRunStatusSummary? status, CancellationToken token)
    {
        if (!_runs.TryGetValue(runId, out var view))
        {
            return Task.CompletedTask;
        }

        if (status is null || !MatchesRevision(view.Snapshot, status))
        {
            return LoadAsync(runId, token, refresh: true);
        }

        var runOutTimes = ReadRunOutTimes(Guid.Parse(runId), status);
        var committed = UpdateRun(runId, latest => MatchesRevision(latest.Snapshot, status) ? latest with
        {
            Status = status,
            Snapshot = MapStatusSummary(latest.Snapshot, status),
            RunOutTimes = runOutTimes
        } : latest);
        return committed is not null && !MatchesRevision(committed.Snapshot, status)
            ? LoadAsync(runId, token, refresh: true) : Task.CompletedTask;
    }

    internal bool IsStatusOlder(AgentWorkbenchSnapshot snapshot) =>
        _runs.GetValueOrDefault(snapshot.Run.RunId)?.Status is { } status && !MatchesRevision(snapshot, status);

    private static bool MatchesRevision(AgentWorkbenchSnapshot snapshot, AgentRunStatusSummary status) =>
        status.CurrentRevisionId.ToString() == snapshot.CurrentRevisionId
        && status.SelectedRevisionId == snapshot.SelectedFinalRevisionId;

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
            UnverifiedGates = status.UnverifiedGates?.Select(AgentProposalViewMapper.MapGate).ToArray() ?? [],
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

        var detailsById = DetailsById(detail.CardDetailState, detail);
        var evaluation = detail.Evaluation;
        var isSelectedFinal = snapshot.SelectedFinalRevisionId == revision;
        var storedGates = AgentProposalViewMapper.EvaluationGates(evaluation?.Gates).Select(AgentProposalViewMapper.MapGate).ToArray();
        // Why: Skipped gates leave the stored evidence incomplete even when the remaining gates pass.
        var missingGates = storedGates.Length != (evaluation?.Gates?.Count ?? 0);
        var gates = isSelectedFinal ? storedGates.Concat(snapshot.UnverifiedGates).ToArray() : storedGates;
        var unmetGoals = AgentProposalViewMapper.EvaluationGoals(evaluation?.Goals).Where(goal => goal.MeetsBounds == false)
            .Select(goal => AgentRevisionExport.FormatUnmetGoal(goal.Goal.Kind, goal.Reason))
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
            Status = missingGates ? AgentDisplayStatus.Unknown
                : AgentRevisionExport.ExportStatus(gates, evaluation?.Decision == AgentEvaluationDecision.Rejected,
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
        var beforeGoals = AgentProposalViewMapper.EvaluationGoals(first.Evaluation?.Goals);
        var afterGoals = AgentProposalViewMapper.EvaluationGoals(second.Evaluation?.Goals);
        var gates = AgentProposalViewMapper.EvaluationGates(first.Evaluation?.Gates).Select(gate => (Revision: firstLabel, Gate: gate))
            .Concat(AgentProposalViewMapper.EvaluationGates(second.Evaluation?.Gates).Select(gate => (Revision: secondLabel, Gate: gate))).ToArray();

        return Diff(firstLabel, secondLabel, baseline, candidate) with
        {
            Goals = afterGoals.Where(goal => goal.Measurement is not null).Select(goal => AgentProposalViewMapper.MapGoal(goal, useThresholds: false) with
            {
                Before = AgentProposalViewMapper.FormatGoalValue(beforeGoals.FirstOrDefault(before => before.GoalIndex == goal.GoalIndex)?.Measurement?.After)
            }).ToArray(),
            Legality = GateEvidence(gate => gate.ValidationReason is AgentDeckValidationReason.LegalityUnknown
                or AgentDeckValidationReason.BannedCard or AgentDeckValidationReason.ColorIdentity or AgentDeckValidationReason.ColorIdentityUnknown),
            RequiredPackages = GateEvidence(gate => gate.ValidationReason is AgentDeckValidationReason.RequiredPackage
                or AgentDeckValidationReason.RequiredPackageConditions),
            TradeOffs = AgentProposalViewMapper.EvaluationGoals(second.Evaluation?.TradeOffs).Select(goal => goal.Reason).ToArray()
        };

        string[] GateEvidence(Func<AgentEvaluationGate, bool> matches) =>
            gates.Where(entry => matches(entry.Gate)).Select(entry =>
                $"{entry.Revision}: {AgentDisplayText.Format(AgentProposalViewMapper.MapGate(entry.Gate).Status)} — {entry.Gate.Reason}").ToArray();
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

    private RunView? UpdateRun(string runId, Func<RunView, RunView> update)
    {
        // Why: Refresh may remove a run before its operation completes.
        while (_runs.TryGetValue(runId, out var view))
        {
            var updated = update(view);
            if (_runs.TryUpdate(runId, updated, view))
            {
                return updated;
            }
        }

        return null;
    }

    private void RecordActivity(string runId, AgentActivityEntry entry, AgentActivityEntry? previous = null) =>
        UpdateRun(runId, view => view with
        {
            Snapshot = view.Snapshot with
            {
                Activity = [.. view.Snapshot.Activity.Where(item => !ReferenceEquals(item, previous)), entry]
            }
        });

    private Task<AgentWorkbenchResult> DispatchDecision(AgentWorkbenchSnapshot snapshot, AgentWorkbenchProposal proposal,
        AgentWorkbenchOperation operation, string? rationale, CancellationToken token)
    {
        const string unavailable = "This action is unavailable.";
        var key = snapshot.Run.RunId;
        var shown = GetViewToken(snapshot, proposal);
        if (_decisions.TryGetValue(key, out var pending))
        {
            return PendingTask(pending);
        }

        var view = _runs.GetValueOrDefault(key);
        var limit = GetLimitState(snapshot, view);
        var isAccept = operation == AgentWorkbenchOperation.Apply;
        if (snapshot.Run.Mode == AgentMode.Analyze || !IsVisible(snapshot, operation)
            || DecisionRunBlock(snapshot, operation, view, limit) is not null
            || proposal.Status != AgentStoredProposalStatus.Pending
            || (isAccept && (proposal.EvaluationCountsBlock is not null || proposal.AcceptancePolicyBlock is not null)))
        {
            return Task.FromResult(snapshot.IsPreview
                ? AgentWorkbenchResult.NotConnected(Guid.Empty, AgentWorkbenchMessages.NotConnected)
                : AgentWorkbenchResult.Rejected(Guid.Empty, unavailable, null));
        }

        if (shown is null)
        {
            return Task.FromResult(AgentWorkbenchResult.MalformedInput(Guid.Empty, InvalidDecisionIdentity));
        }

        var runId = Guid.Parse(key);
        var request = isAccept ? null : new AgentRejectRequest { RunId = runId, View = shown, Rationale = rationale! };
        if (request?.Validate() is { } error)
        {
            return Task.FromResult(AgentWorkbenchResult.MalformedInput(Guid.Empty, error));
        }

        var completion = new TaskCompletionSource<AgentWorkbenchResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var candidate = new PendingDecision(operation, shown, rationale, completion.Task);
        var winner = _decisions.GetOrAdd(key, candidate);
        if (ReferenceEquals(winner, candidate))
        {
            _ = CompleteAsync(shown);
        }

        return PendingTask(winner);

        Task<AgentWorkbenchResult> PendingTask(PendingDecision decision) =>
            decision.Operation == operation && decision.View == shown && decision.Rationale == rationale
                ? decision.Task
                : Task.FromResult(AgentWorkbenchResult.Rejected(Guid.Empty, DecisionInFlight, null));

        async Task CompleteAsync(AgentProposalViewToken decisionView)
        {
            try
            {
                completion.SetResult(await ExecuteAsync(decisionView));
            }
            catch (Exception exception)
            {
                completion.SetException(exception);
            }
        }

        async Task<AgentWorkbenchResult> ExecuteAsync(AgentProposalViewToken decisionView)
        {
            var entry = new AgentActivityEntry { Operation = AgentDisplayText.Format(operation), State = "Running", Time = timeProvider.GetUtcNow() };
            var context = OwnerContext();
            try
            {
                RecordActivity(key, entry);
                token.ThrowIfCancellationRequested();
                var result = request is null
                    ? await proposals.ApplyAsync(runId, decisionView, context, token)
                    : await proposals.RejectAsync(request, context, token);
                // Why: The reload still honors caller cancellation. The decision may already be stored,
                // so a cancelled or failed reload must not replace the service result.
                try
                {
                    await RefreshProposalAsync(key, decisionView.PreviewId,
                        isAccept ? AgentStoredProposalStatus.Applied : AgentStoredProposalStatus.Rejected, result, token);
                }
                catch (Exception exception) when (exception is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
                {
                    try
                    {
                        logger.LogWarning(exception is OperationCanceledException ? null : exception,
                            "Reload after a decision failed for run {RunId} during {Operation} with exception type {ExceptionType}. The service result was kept.",
                            runId, operation, exception.GetType().Name);
                    }
                    catch (Exception)
                    {
                        // A logging provider failure must not replace the decision result.
                    }
                }
                result = ProjectDecisionRefusal(key, decisionView.PreviewId, result);
                RecordActivity(key, entry with { State = ActivityState(result.Outcome), Outcome = result.Message }, entry);
                return result;
            }
            catch (OperationCanceledException)
            {
                var result = AgentWorkbenchResult.Cancelled(context.OperationId, "The operation was cancelled.");
                RecordActivity(key, entry with { State = "Cancelled", Outcome = result.Message }, entry);
                return result;
            }
            catch
            {
                RecordActivity(key, entry with { State = "Failed" }, entry);
                throw;
            }
            finally
            {
                _decisions.TryRemove(key, out _);
            }
        }
    }

    private AgentWorkbenchResult ProjectDecisionRefusal(string key, AgentPreviewId previewId, AgentWorkbenchResult result)
    {
        if (result.Outcome == AgentWorkbenchOutcome.Succeeded)
        {
            ClearDecisionRefusal(key);
            return result;
        }

        string? message = null;
        var updated = UpdateRun(key, view =>
        {
            message = DecisionRefusalMessage(view, previewId, result);
            return message is null ? view : view with
            {
                Snapshot = view.Snapshot with { DecisionRefusal = new(previewId, result.Outcome, message) }
            };
        });
        return updated is null || message is null || message == result.Message ? result : result with { Message = message };
    }

    private static string? DecisionRefusalMessage(RunView view, AgentPreviewId previewId, AgentWorkbenchResult result)
    {
        if (result.Outcome == AgentWorkbenchOutcome.Stale)
        {
            return Regex.Replace(result.Message,
                @"\AThe run moved to (?<current>[0-9a-f-]{36})\. This proposal was made against (?<base>[0-9a-f-]{36})\.\z",
                match => $"The run moved to {Label(match.Groups["current"].Value)}. This proposal was made against {Label(match.Groups["base"].Value)}.");
        }

        if (result.ErrorCode == AgentErrorCode.ProposalAlreadyDecided)
        {
            return result.Message;
        }

        // The apply reply can omit the evaluation rationale, but the store records it with the refusal code.
        var source = view.ProposalSources.FirstOrDefault(source => source.Preview.PreviewId == previewId);
        return source is { Decision: { RefusalCode: not null, Rationale: { } rationale } decision }
            && decision.RefusalCode == result.ErrorCode && rationale == source.Preview.Evaluation?.Reason
            ? rationale
            : null;

        string Label(string identifier) => Guid.TryParseExact(identifier, "D", out var id)
            ? KnownRevisionLabel(view.Snapshot, id) ?? identifier
            : identifier;
    }

    private static string ActivityState(AgentWorkbenchOutcome outcome) => outcome switch
    {
        AgentWorkbenchOutcome.Succeeded => "Completed",
        AgentWorkbenchOutcome.Cancelled => "Cancelled",
        AgentWorkbenchOutcome.TimedOut => "Timed out",
        _ => "Failed"
    };

    private Task<string> Dispatch(AgentWorkbenchSnapshot snapshot, AgentWorkbenchOperation operation,
        string? historicalRevision, Func<Guid, AgentWorkbenchOperationContext, Task<(string Message, AgentWorkbenchOutcome Outcome)>> execute)
    {
        const string unavailable = "This action is unavailable.";
        var key = (snapshot.Run.RunId, operation);
        if (_pending.TryGetValue(key, out var pending))
        {
            return pending.Value;
        }

        if (!CanDispatch(snapshot, operation, historicalRevision))
        {
            return Task.FromResult(snapshot.IsPreview ? AgentWorkbenchMessages.NotConnected : unavailable);
        }

        return _pending.GetOrAdd(key, _ => new Lazy<Task<string>>(ExecuteAsync)).Value;

        async Task<string> ExecuteAsync()
        {
            var entry = new AgentActivityEntry { Operation = AgentDisplayText.Format(operation), State = "Running", Time = timeProvider.GetUtcNow() };
            RecordActivity(key.Item1, entry);
            try
            {
                var (message, outcome) = await execute(Guid.Parse(snapshot.Run.RunId), OwnerContext());
                var state = ActivityState(outcome);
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
