using System.Diagnostics.CodeAnalysis;
using System.Security;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;

namespace DeckFlow.Core.Agent;

/// <summary>Persists private agent runs and their immutable, content-addressed JSON blobs.</summary>
/// <remarks>
/// Configure a private data directory outside the public checkout. Windows run directories are
/// created with a protected ACL granting FullControl to the current user and Local SYSTEM.
/// Integrity hashes detect corruption and assume a trusted filesystem.
/// </remarks>
public sealed partial class AgentRunStore
{
    /// <summary>Test-only hook that runs before an observation is written; production code never sets it.</summary>
    internal Action? BeforeObservationWrite { get; set; }

    internal const string StateFileName = "state.json";
    private const string TempSuffix = ".tmp-";
    private const UnixFileMode PrivateFileMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private const UnixFileMode PrivateDirectoryMode = PrivateFileMode | UnixFileMode.UserExecute;
    private const UnixFileMode GroupOrOtherMode =
        UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute
        | UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;
    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly string? _runRoot;
    private readonly IAgentRunRootProbe _rootProbe;
    private readonly TimeProvider _timeProvider;
    private readonly int _retryCount;
    private readonly TimeSpan _retryDelay;
    private readonly Func<AgentGameChangerList?>? _readGameChangerList;

    /// <summary>Creates a store configured for the supplied private data directory.</summary>
    /// <param name="runRoot">The configured data directory containing the agent-runs directory.</param>
    /// <param name="rootProbe">The provider that classifies the configured volume.</param>
    /// <param name="timeProvider">The clock used to timestamp state commits.</param>
    /// <param name="retryCount">The number of retries after the initial lock or replace attempt.</param>
    /// <param name="retryDelay">The time between retries, defaulting to 100 milliseconds.</param>
    /// <param name="readGameChangerList">Reads the current shipped Game Changer list, if available.</param>
    public AgentRunStore(
        string? runRoot,
        IAgentRunRootProbe rootProbe,
        TimeProvider timeProvider,
        int retryCount = 10,
        TimeSpan? retryDelay = null,
        Func<AgentGameChangerList?>? readGameChangerList = null)
    {
        ArgumentNullException.ThrowIfNull(rootProbe);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentOutOfRangeException.ThrowIfNegative(retryCount);
        var delay = retryDelay ?? TimeSpan.FromMilliseconds(100);
        ArgumentOutOfRangeException.ThrowIfLessThan(delay, TimeSpan.Zero, nameof(retryDelay));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(delay, TimeSpan.FromMilliseconds(int.MaxValue), nameof(retryDelay));

        _runRoot = runRoot;
        _rootProbe = rootProbe;
        _timeProvider = timeProvider;
        _retryCount = retryCount;
        _retryDelay = delay;
        _readGameChangerList = readGameChangerList;
    }

    /// <summary>Opens the last committed state and removes interrupted state writes under the run lock.</summary>
    public AgentRunStoreResult<AgentRunState> Open(string runId) =>
        WithLockedState(runId, create: false, (_, _, state) =>
            AgentRunStoreResult<AgentRunState>.Success(state!));

    /// <summary>Reopens a run with the original user authorization and all prior charges.</summary>
    public AgentRunStoreResult<AgentRunState> Open(string runId, AgentRunAuthorization authorization) =>
        WithLockedState(runId, create: false, (_, _, state) =>
        {
            if (authorization is not { AuthorizedBy: AgentAuthority.User })
            {
                throw new StoreException(AgentErrorCode.UserAuthorizationRequired);
            }

            var committed = state!;
            if (!CanonicalBytes(committed.RunSpec.Authorization).AsSpan().SequenceEqual(CanonicalBytes(authorization)))
            {
                throw new StoreException(AgentErrorCode.BudgetOverrideForbidden);
            }

            return AgentRunStoreResult<AgentRunState>.Success(committed);
        });

    /// <summary>Creates a new user-authorized run and stores its initial revision and optional evidence.</summary>
    public AgentRunStoreResult<AgentRunState> Create(
        AgentRunSpec runSpec,
        AgentDeckRevision initialRevision,
        IReadOnlyList<JsonElement>? blobs = null) =>
        WithLockedState(runSpec.RunId.ToString("D"), create: true, (runDirectory, id, previous) =>
        {
            EnsureNotFinalized(previous);
            if (runSpec.Authorization is not { AuthorizedBy: AgentAuthority.User } authorization)
            {
                throw new StoreException(AgentErrorCode.UserAuthorizationRequired);
            }

            if (previous is not null)
            {
                throw new StoreException(AgentErrorCode.RunAlreadyExists);
            }

            var state = new AgentRunState
            {
                RunId = id,
                RunSpec = runSpec,
                CurrentRevisionId = initialRevision.RevisionId,
                InitialRevisionId = initialRevision.RevisionId,
            };
            if (!IsValidState(state, id, creating: true)
                || !IsValidRevision(initialRevision)
                || initialRevision.BaseRevisionId is not null
                || runSpec.ParentRunId == Guid.Empty
                || runSpec.ParentRunId == id
                || authorization.RunFamilyId == Guid.Empty
                || authorization.Mode != runSpec.Mode
                || authorization.InputHash != runSpec.InitialDeckHash
                || initialRevision.DeckHash != runSpec.InitialDeckHash
                || !IsValidBudget(authorization.Budget)
                || blobs?.Any(blob => blob.ValueKind == JsonValueKind.Undefined) == true)
            {
                throw new StoreException(AgentErrorCode.InvalidRunInput);
            }

            if (runSpec.ParentRunId is { } parentId)
            {
                var parent = WithRun(parentId.ToString("D"), (parentDirectory, parentRunId) =>
                    AgentRunStoreResult<AgentRunState?>.Success(ReadCommittedState(parentDirectory, parentRunId)));
                if (parent.Value is null)
                {
                    throw new StoreException(AgentErrorCode.ParentRunNotFound);
                }
            }

            return CommitState(runDirectory, StoreRevision(runDirectory, state, initialRevision), blobs, replace: false);
        });

    /// <summary>Durably reserves the cost of an observation or preview before the caller starts it.</summary>
    public AgentRunStoreResult<AgentReservation> Reserve(string runId, AgentOperation operation) =>
        Reserve(runId, operation, source: null, expectedRevisionId: null, canonicalNames: null);

    /// <summary>Reserves an observation, verifies its source context, and optionally binds that context.</summary>
    public AgentRunStoreResult<AgentReservation> Reserve(
        string runId, AgentOperation operation, AgentObservationSourceContext source, Guid expectedRevisionId,
        bool bindObservationSource = true) =>
        Reserve(runId, operation, source, expectedRevisionId, canonicalNames: null, bindObservationSource: bindObservationSource);

    /// <summary>Checks the base revision's sealed Game Changer cap before reserving a proposal.</summary>
    public AgentRunStoreResult<AgentReservation> ReservePreview(
        string runId, Guid expectedRevisionId, IReadOnlyDictionary<Guid, string> canonicalNames) =>
        Reserve(runId, AgentOperation.Preview, source: null, expectedRevisionId, canonicalNames);

    /// <summary>Reserves and charges a Spellbook observation for a stored preview candidate.</summary>
    public AgentRunStoreResult<AgentReservation> ReservePreviewPackageObservation(
        string runId, string previewId, Guid candidateRevisionId, string candidateDeckHash,
        AgentObservationSourceContext source)
    {
        var result = Update(runId, (directory, state) =>
        {
            EnsureAnalyzeOperationAvailable(state);
            var preview = LoadRevisionPreview(directory, state, previewId);
            EnsureCurrentRevision(state, preview.Changes.BaseRevisionId);
            var candidate = preview.Candidate.Revision;
            if (candidate.RevisionId != candidateRevisionId || candidate.DeckHash != candidateDeckHash
                || source is null || !IsHash(source.ContextHash))
            {
                throw new StoreException(AgentErrorCode.InvalidRunInput);
            }

            EnsureObservationSource(state, source);
            return ChargeReservation(state, AgentOperation.Observe, source, out _);
        });
        return result.Error is { } error
            ? AgentRunStoreResult<AgentReservation>.Failure(error)
            : AgentRunStoreResult<AgentReservation>.Success(result.Value!.Reservations[^1]);
    }

    private AgentRunStoreResult<AgentReservation> Reserve(
        string runId,
        AgentOperation operation,
        AgentObservationSourceContext? source,
        Guid? expectedRevisionId,
        IReadOnlyDictionary<Guid, string>? canonicalNames,
        bool bindObservationSource = true,
        Func<string, AgentRunState, AgentReservation, AgentRunState>? complete = null)
    {
        string? diagnostic = null;
        var result = Update(runId, (runDirectory, state) =>
        {
            if (operation is not (AgentOperation.Observe or AgentOperation.Preview))
            {
                throw new StoreException(AgentErrorCode.InvalidRunInput);
            }

            if (source is not null)
            {
                if (operation != AgentOperation.Observe || !IsHash(source.ContextHash))
                {
                    throw new StoreException(AgentErrorCode.InvalidRunInput);
                }

                EnsureVersionTarget(state, expectedRevisionId!.Value);
                EnsureObservationSource(state, source);
            }

            if (operation == AgentOperation.Preview && expectedRevisionId is { } revisionId)
            {
                EnsureVersionTarget(state, revisionId);
            }

            if (operation == AgentOperation.Preview && state.RunSpec.Constraints.GameChangerCap.HasValue)
            {
                if (expectedRevisionId is null || canonicalNames is null
                    || LoadRevision(runDirectory, state, expectedRevisionId.Value) is not { } revision)
                {
                    diagnostic = "Game Changer cap preflight requires the current canonical revision.";
                    throw new StoreException(AgentErrorCode.GameChangerCapUnknown);
                }

                var cap = AgentGameChangerCap.Evaluate(
                    state.RunSpec, _readGameChangerList?.Invoke(), revision.Entries, canonicalNames)!;
                if (cap.RequiredGameChangerQuantity > cap.Cap)
                {
                    diagnostic = FormattableString.Invariant(
                        $"Locked and required Game Changers total {cap.RequiredGameChangerQuantity} against a cap of {cap.Cap}.");
                    throw new StoreException(AgentErrorCode.RequiredGameChangersExceedCap);
                }
                // A known over-cap base can still be repaired by a proposal.
                if (cap.Status == AgentGameChangerCapStatus.Unknown)
                {
                    diagnostic = cap.Diagnostic;
                    throw new StoreException(AgentErrorCode.GameChangerCapUnknown);
                }
            }

            var reserved = ChargeReservation(state, operation, bindObservationSource ? source : null, out var reservation);
            return complete is null ? reserved : complete(runDirectory, reserved, reservation);
        });
        return result.Error is { } error
            ? AgentRunStoreResult<AgentReservation>.Failure(error) with { Diagnostic = diagnostic }
            : AgentRunStoreResult<AgentReservation>.Success(result.Value!.Reservations[^1]);
    }

    private static void EnsureObservationSource(AgentRunState state, AgentObservationSourceContext source)
    {
        if (source.Source != state.RunSpec.Authorization.KnowledgeSource
            || (state.ObservationSource is not null && state.ObservationSource != source))
        {
            throw new StoreException(AgentErrorCode.ObservationSourceMismatch);
        }
    }

    private AgentRunState ChargeReservation(
        AgentRunState state, AgentOperation operation, AgentObservationSourceContext? source, out AgentReservation reservation)
    {
        reservation = CreateReservation(state, operation, _timeProvider.GetUtcNow());
        return state with
        {
            ObservationSource = state.ObservationSource ?? source,
            Reservations = [.. state.Reservations, reservation],
        };
    }

    /// <summary>Records the outcome of a reservation while retaining its charge.</summary>
    public AgentRunStoreResult<AgentRunState> Complete(string runId, Guid reservationId, AgentReservationStatus outcome) =>
        Update(runId, (_, state) => WithCompletedReservation(state, reservationId, outcome));

    /// <summary>Atomically completes an observation, stores its evidence, and records any source incident.</summary>
    public AgentRunStoreResult<AgentRunState> Complete<T>(
        string runId,
        Guid reservationId,
        AgentReservationStatus outcome,
        AgentEvidence<T> evidence,
        AgentObservationHealth? health,
        string? cacheKey) =>
        CompleteObservation(runId, reservationId, outcome, evidence, health, cacheKey is null ? [] : [cacheKey]);

    /// <summary>Completes a reservation and indexes its evidence under each supplied cache key atomically.</summary>
    public AgentRunStoreResult<AgentRunState> CompleteObservation<T>(
        string runId,
        Guid reservationId,
        AgentReservationStatus outcome,
        AgentEvidence<T> evidence,
        AgentObservationHealth? health,
        IReadOnlyList<string> cacheKeys) =>
        Update(runId, (runDirectory, state) =>
        {
            var reservation = state.Reservations.FirstOrDefault(entry => entry.ReservationId == reservationId);
            if (reservation is not { Operation: AgentOperation.Observe })
            {
                throw new StoreException(AgentErrorCode.ReservationNotFound);
            }

            var next = WithCompletedReservation(state, reservationId, outcome);
            if (ReferenceEquals(next, state))
            {
                return state;
            }

            BeforeObservationWrite?.Invoke();
            var hash = WriteBlob(runDirectory, JsonSerializer.SerializeToElement(evidence, JsonOptions));
            var cache = state.ObservationCache;
            if (cacheKeys.Count > 0)
            {
                var indexed = new Dictionary<string, string>(cache, StringComparer.Ordinal);
                foreach (var cacheKey in cacheKeys)
                {
                    indexed[cacheKey] = hash;
                }

                cache = indexed;
            }

            return next with
            {
                BlobHashes = [.. state.BlobHashes, hash],
                ObservationHealth = health is null ? state.ObservationHealth : [.. state.ObservationHealth, health],
                ObservationCache = cache,
            };
        }, allowFinalized: true);

    private static AgentRunState WithCompletedReservation(AgentRunState state, Guid reservationId, AgentReservationStatus outcome)
    {
        if (outcome is not (AgentReservationStatus.Succeeded or AgentReservationStatus.Failed or AgentReservationStatus.Abandoned))
        {
            throw new StoreException(AgentErrorCode.InvalidRunInput);
        }

        var reservation = state.Reservations.FirstOrDefault(entry => entry.ReservationId == reservationId)
            ?? throw new StoreException(AgentErrorCode.ReservationNotFound);
        if (reservation.Status == outcome)
        {
            return state;
        }

        if (reservation.Status != AgentReservationStatus.Pending)
        {
            throw new StoreException(AgentErrorCode.InvalidRunInput);
        }

        var completed = reservation with { Status = outcome };
        return state with
        {
            Reservations = state.Reservations.Select(entry => entry.ReservationId == reservationId ? completed : entry).ToArray(),
        };
    }

    /// <summary>Stores a revision and charges its acceptance if the expected base is still current.</summary>
    public AgentRunStoreResult<AgentRunState> Apply(string runId, Guid expectedBaseRevisionId, AgentDeckRevision newRevision)
    {
        string? diagnostic = null;
        var result = Update(runId, (runDirectory, state) =>
        {
            EnsureAnalyzeOperationAvailable(state);
            EnsureProposalDecisionAvailable(state,
                FindProposalForRevision(runDirectory, state, newRevision.RevisionId), ref diagnostic);
            return ApplyRevision(runDirectory, state, expectedBaseRevisionId, newRevision, _timeProvider.GetUtcNow());
        });
        return result with { Diagnostic = diagnostic };
    }

    private AgentRunState ApplyRevision(
        string runDirectory, AgentRunState state, Guid expectedBaseRevisionId, AgentDeckRevision newRevision,
        DateTimeOffset now, string? rationale = null, IReadOnlyList<string>? evidenceHashes = null, bool reuseStored = false)
    {
        EnsureAnalyzeOperationAvailable(state);
        // Why: Build must apply through a validated preview.
        if (state.RunSpec.Mode == AgentMode.Build && !reuseStored)
        {
            throw new StoreException(AgentErrorCode.RevisionEvidenceMissing);
        }

        EnsureCurrentRevision(state, expectedBaseRevisionId);
        var alreadyStored = state.RevisionHashes.TryGetValue(newRevision.RevisionId, out var existingHash);
        if (!IsValidRevision(newRevision)
            || newRevision.BaseRevisionId != expectedBaseRevisionId
            || newRevision.RevisionId == InitialRevisionId(state)
            || (alreadyStored && (!reuseStored || existingHash != RevisionContentHash(newRevision))))
        {
            throw new StoreException(AgentErrorCode.InvalidRunInput);
        }

        var reservation = CreateReservation(state, AgentOperation.Apply, now) with { Status = AgentReservationStatus.Succeeded };
        var next = (alreadyStored ? state : StoreRevision(runDirectory, state, newRevision)) with
        {
            CurrentRevisionId = newRevision.RevisionId,
            Reservations = [.. state.Reservations, reservation],
        };
        return RecordDecision(next, AgentOperation.Apply, newRevision.RevisionId, now, rationale, evidenceHashes);
    }

    /// <summary>Records a rejected preview without charging the run or advancing its current revision.</summary>
    public AgentRunStoreResult<AgentRunState> Reject(string runId, Guid revisionId)
    {
        string? diagnostic = null;
        var result = Update(runId, (runDirectory, state) =>
        {
            EnsureProposalDecisionAvailable(state,
                FindProposalForRevision(runDirectory, state, revisionId), ref diagnostic);
            if (revisionId == Guid.Empty)
            {
                throw new StoreException(AgentErrorCode.InvalidRunInput);
            }

            return RecordDecision(state, AgentOperation.Reject, revisionId, _timeProvider.GetUtcNow());
        });
        return result with { Diagnostic = diagnostic };
    }

    /// <summary>Restores the current revision's base if the expected revision is still current.</summary>
    public AgentRunStoreResult<AgentRunState> Rollback(string runId, Guid expectedCurrentRevisionId) =>
        Update(runId, (runDirectory, state) =>
        {
            EnsureAnalyzeOperationAvailable(state);
            EnsureCurrentRevision(state, expectedCurrentRevisionId);
            var current = LoadRevision(runDirectory, state, expectedCurrentRevisionId);
            if (current?.BaseRevisionId is not { } baseRevisionId)
            {
                throw new StoreException(AgentErrorCode.InvalidRunInput);
            }

            return RestoreRevision(state, baseRevisionId, expectedCurrentRevisionId, _timeProvider.GetUtcNow());
        });

    /// <summary>Finalizes a stored revision or returns its original finalization on retry.</summary>
    public AgentRunStoreResult<AgentRunFinalization> Finish(string runId, Guid selectedRevisionId) =>
        FinishRevision(runId, selectedRevisionId);

    internal AgentRunStoreResult<AgentRunFinalization> FinishRevision(
        string runId, Guid selectedRevisionId, Guid? expectedCurrentId = null, AgentEvaluationResult? evaluation = null,
        Guid? packageEvidenceId = null)
    {
        var result = Update(runId, (runDirectory, state) =>
        {
            EnsureAnalyzeOperationAvailable(state);
            if (state.Finalization is { } existing)
            {
                return existing.SelectedRevisionId == selectedRevisionId
                    ? state
                    : throw new StoreException(AgentErrorCode.RunFinalized);
            }

            if (expectedCurrentId is { } currentId)
            {
                EnsureCurrentRevision(state, currentId);
            }

            // Why: Build finalization requires the workflow's final checks on the current revision.
            if (state.RunSpec.Mode == AgentMode.Build
                && (selectedRevisionId != state.CurrentRevisionId
                    || evaluation?.StoppingReason != AgentEvaluationStoppingReason.Satisfied))
            {
                throw new StoreException(AgentErrorCode.NoEligibleRevision);
            }

            var revision = LoadRevision(runDirectory, state, selectedRevisionId);
            if (evaluation is null)
            {
                var inventory = revision is not null && state.RunSpec.Constraints.RequiredPackages.Any(
                    package => package.RequiresSpellbookEvidence)
                    ? ReadLatestComboInventory(runDirectory, state, revision)
                    : null;
                if (AgentComboInventory.GetRequiredPackageBlockers(state.RunSpec, revision?.Entries ?? [], inventory).Count > 0)
                {
                    throw new StoreException(AgentErrorCode.RequiredPackageUnverified);
                }
            }

            if (evaluation is not null && state.RunSpec.Mode != AgentMode.Build && revision is not null)
            {
                var preview = LoadAppliedPreview(runDirectory, state, selectedRevisionId);
                var selected = SelectRevisionPackageEvidence(runDirectory, state, revision, preview);
                if (selected.Evidence?.EvidenceId != packageEvidenceId)
                {
                    throw new StoreException(AgentErrorCode.RequiredPackageUnverified);
                }
            }

            var now = _timeProvider.GetUtcNow();
            var finalization = new AgentRunFinalization
            {
                SelectedRevisionId = selectedRevisionId,
                DeckHash = revision?.DeckHash ?? state.RunSpec.InitialDeckHash,
                FinalizedAt = now,
                PackageEvidenceId = NeedsSpellbookEvidence(state) ? packageEvidenceId : null,
            };
            IReadOnlyList<string> evidenceHashes = [];
            if (evaluation is not null)
            {
                state = StoreRevisionArtifact(runDirectory, state, evaluation, out var hash);
                evidenceHashes = [hash];
            }

            return RecordDecision(state with { Finalization = finalization }, AgentOperation.Finish, selectedRevisionId, now,
                evaluation?.Reason, evidenceHashes);
        }, allowFinalized: true);
        return result.Error is { } error
            ? AgentRunStoreResult<AgentRunFinalization>.Failure(error)
            : AgentRunStoreResult<AgentRunFinalization>.Success(result.Value!.Finalization!);
    }

    /// <summary>Reads a stored revision snapshot. Legacy initial revisions have no indexed snapshot.</summary>
    public AgentRunStoreResult<AgentDeckRevision> ReadRevision(string runId, Guid revisionId) =>
        WithLockedState(runId, create: false, (runDirectory, _, state) =>
            AgentRunStoreResult<AgentDeckRevision>.Success(LoadRevision(runDirectory, state!, revisionId)
                ?? throw new StoreException(AgentErrorCode.StateMissing)));

    /// <summary>Appends an inferred intent snapshot linked to the run's current deck revision.</summary>
    public AgentRunStoreResult<AgentRunState> ReviseIntent(string runId, AgentIntentRevision revision) =>
        Update(runId, (runDirectory, state) =>
        {
            if (revision.DeckRevisionId == Guid.Empty)
            {
                throw new StoreException(AgentErrorCode.InvalidRunInput);
            }

            var deckRevision = LoadRevision(runDirectory, state, state.CurrentRevisionId)
                ?? throw new StoreException(AgentErrorCode.RevisionNotFound);
            var result = state.GetIntentModel().Revise(deckRevision, revision);
            if (result.Error is { } error)
            {
                throw new StoreException(error);
            }

            return state with { IntentRevisions = result.Value!.Revisions };
        });

    /// <summary>Appends an immutable card catalog extension to the current revision's run.</summary>
    public AgentRunStoreResult<AgentRunState> AppendCatalogExtension(string runId, Guid baseRevisionId, JsonElement catalog) =>
        Update(runId, (runDirectory, state) =>
        {
            EnsureCurrentRevision(state, baseRevisionId);
            var hash = WriteBlob(runDirectory, catalog);
            return state.CatalogExtensionHashes.Contains(hash, StringComparer.Ordinal)
                ? state
                : state with
                {
                    BlobHashes = [.. state.BlobHashes, hash],
                    CatalogExtensionHashes = [.. state.CatalogExtensionHashes, hash]
                };
        });

    /// <summary>Records a ruling save around caller-supplied work while holding the run lock.</summary>
    /// <typeparam name="T">The caller's result type.</typeparam>
    /// <param name="runId">The id of the run to record the save on.</param>
    /// <param name="prepare">Receives the committed state after recovery. Throw to stop before writing a new record.</param>
    /// <param name="save">Receives the committed pending record and returns whether the ruling was saved with the caller's result.</param>
    /// <returns>The caller's result or an error from the run store.</returns>
    /// <remarks>Callback exceptions propagate to the caller. If the save callback throws, the record remains pending.</remarks>
    public AgentRunStoreResult<T> SaveRuling<T>(
        string runId,
        Func<AgentRunState, AgentRulingSaveRequest> prepare,
        Func<AgentRulingSaveRecord, (bool Saved, T Result)> save)
    {
        try
        {
            return WithLockedState(runId, create: false, (runDirectory, _, committed) =>
            {
                var state = committed!;
                EnsureNotFinalized(state);
                EnsureUserAuthorized(state);
                state = CommitRulingSaveLeftovers(runDirectory, state);

                var request = InvokeRulingCallback(prepare, state);

                if (!Enum.IsDefined(request.Scope) || request.CardName is null || request.Reason is null
                    || request.RolesAdded is null || request.RolesRemoved is null)
                {
                    throw new StoreException(AgentErrorCode.InvalidRunInput);
                }

                var record = new AgentRulingSaveRecord(Guid.NewGuid(), request.CardId, request.CardName, request.Scope,
                    Array.AsReadOnly(request.RolesAdded.ToArray()), Array.AsReadOnly(request.RolesRemoved.ToArray()),
                    request.Reason, _timeProvider.GetUtcNow(), AgentRulingSaveOutcome.Pending);
                var previousRecords = state.RulingSaves ?? [];
                // Why: A process may stop during the external write, so the attempt must be committed first.
                state = CommitState(runDirectory, state with { RulingSaves = [.. previousRecords, record] }, blobs: null, replace: true).Value!;

                var (saved, saveResult) = InvokeRulingCallback(save, record);
                var outcome = saved ? AgentRulingSaveOutcome.Saved : AgentRulingSaveOutcome.Failed;
                CommitState(runDirectory, state with { RulingSaves = [.. previousRecords, record with { Outcome = outcome }] },
                    blobs: null, replace: true);
                return AgentRunStoreResult<T>.Success(saveResult);
            });
        }
        catch (RulingCallbackException exception)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(exception.InnerException!);
            throw;
        }
    }

    /// <summary>Marks pending ruling saves unconfirmed on an active, user-authorized run.</summary>
    /// <param name="runId">The id of the run to recover.</param>
    /// <returns>The resulting state, or the original state if the run was finalized or had no pending saves.</returns>
    public AgentRunStoreResult<AgentRunState> MarkRulingSaveLeftovers(string runId) =>
        WithLockedState(runId, create: false, (runDirectory, _, committed) =>
        {
            var state = committed!;
            if (state.Finalization is not null)
            {
                return AgentRunStoreResult<AgentRunState>.Success(state);
            }

            EnsureUserAuthorized(state);
            return AgentRunStoreResult<AgentRunState>.Success(CommitRulingSaveLeftovers(runDirectory, state));
        });

    /// <summary>Reads and verifies an immutable JSON blob addressed by its lowercase SHA-256 hash.</summary>
    public AgentRunStoreResult<JsonElement> ReadBlob(string runId, string hash) =>
        WithRun(runId, (runDirectory, _) =>
        {
            if (!IsHash(hash))
            {
                return AgentRunStoreResult<JsonElement>.Failure(AgentErrorCode.PathTraversal);
            }

            var bytes = ReadVerifiedBlob(BlobPath(runDirectory, hash), hash);
            if (bytes is null)
            {
                return AgentRunStoreResult<JsonElement>.Failure(AgentErrorCode.StateMissing);
            }

            using var document = JsonDocument.Parse(bytes);
            return AgentRunStoreResult<JsonElement>.Success(document.RootElement.Clone());
        });

    // Retains the low-level save behavior for legacy state. Authorized runs use the typed transitions.
    internal AgentRunStoreResult<AgentRunState> Save(AgentRunState state, IReadOnlyList<JsonElement>? blobs = null) =>
        WithLockedState(state.RunId.ToString("D"), create: true, (runDirectory, id, previous) =>
        {
            EnsureNotFinalized(previous);
            if (!IsValidState(state, id)
                || (previous is not null && (previous.RunSpec.Authorization.AuthorizedBy != AgentAuthority.Unknown
                    || !CanonicalBytes(previous.RunSpec).AsSpan().SequenceEqual(CanonicalBytes(state.RunSpec))))
                || blobs?.Any(blob => blob.ValueKind == JsonValueKind.Undefined) == true)
            {
                throw new StoreException(AgentErrorCode.InvalidRunInput);
            }

            return CommitState(runDirectory, state, blobs, previous is not null);
        });

    private AgentRunStoreResult<AgentRunState> Update(
        string runId,
        Func<string, AgentRunState, AgentRunState> update,
        bool allowFinalized = false) =>
        WithLockedState(runId, create: false, (runDirectory, _, committed) =>
        {
            var state = committed!;
            if (!allowFinalized)
            {
                EnsureNotFinalized(state);
            }

            if (state.RunSpec.Authorization.AuthorizedBy != AgentAuthority.User)
            {
                throw new StoreException(AgentErrorCode.UserAuthorizationRequired);
            }

            var next = update(runDirectory, state);
            return ReferenceEquals(next, state)
                ? AgentRunStoreResult<AgentRunState>.Success(state)
                : CommitState(runDirectory, next, blobs: null, replace: true);
        });

    private AgentRunState CommitRulingSaveLeftovers(string runDirectory, AgentRunState state)
    {
        if (state.RulingSaves is not { } records || !records.Any(record => record.Outcome == AgentRulingSaveOutcome.Pending))
        {
            return state;
        }

        // Why: Only the saving process can confirm whether its external write succeeded.
        var recovered = records.Select(record => record.Outcome == AgentRulingSaveOutcome.Pending
            ? record with { Outcome = AgentRulingSaveOutcome.Unconfirmed }
            : record).ToArray();
        return CommitState(runDirectory, state with { RulingSaves = recovered }, blobs: null, replace: true).Value!;
    }

    private static void EnsureUserAuthorized(AgentRunState state)
    {
        if (state.RunSpec.Authorization.AuthorizedBy != AgentAuthority.User)
        {
            throw new StoreException(AgentErrorCode.UserAuthorizationRequired);
        }
    }

    private static TResult InvokeRulingCallback<TInput, TResult>(Func<TInput, TResult> callback, TInput input)
    {
        try
        {
            return callback(input);
        }
        catch (Exception exception)
        {
            // Why: The run store classifies its own storage errors, while callback exceptions must reach the caller.
            throw new RulingCallbackException(exception);
        }
    }

    private sealed class RulingCallbackException(Exception innerException) : Exception(null, innerException)
    {
    }

    private AgentRunStoreResult<T> WithLockedState<T>(
        string runId,
        bool create,
        Func<string, Guid, AgentRunState?, AgentRunStoreResult<T>> action) =>
        WithRun(runId, (runDirectory, id) =>
        {
            if (create)
            {
                CreateRunDirectory(runDirectory);
            }
            else if (!Directory.Exists(runDirectory))
            {
                return AgentRunStoreResult<T>.Failure(AgentErrorCode.StateMissing);
            }

            using var processLock = AcquireLock(runDirectory);
            var previous = RecoverAndReadState(runDirectory, id);
            if (previous is null && !create)
            {
                return AgentRunStoreResult<T>.Failure(AgentErrorCode.StateMissing);
            }

            return action(runDirectory, id, previous);
        });

    private static byte[] CanonicalBytes<T>(T value) => Canonicalize(JsonSerializer.SerializeToElement(value, JsonOptions));

    private static void EnsureNotFinalized(AgentRunState? state)
    {
        if (state?.Finalization is not null)
        {
            throw new StoreException(AgentErrorCode.RunFinalized);
        }
    }

    private static void EnsureCurrentRevision(AgentRunState state, Guid expectedRevisionId)
    {
        if (state.CurrentRevisionId != expectedRevisionId)
        {
            throw new StoreException(AgentErrorCode.StaleRevision);
        }
    }

    private static bool IsValidBudget(AgentBudgetSeal seal) =>
        seal.Limits is { Observations: >= 0, Proposals: >= 0, AcceptedRevisions: >= 0 } limits
        && limits.Duration > TimeSpan.Zero
        && seal.Deadline - seal.StartedAt == limits.Duration;

    private static AgentReservation CreateReservation(AgentRunState state, AgentOperation operation, DateTimeOffset now)
    {
        var budget = state.RunSpec.Authorization.Budget;
        if (now >= budget.Deadline)
        {
            throw new StoreException(AgentErrorCode.DeadlineExpired);
        }

        var cost = AgentCostTable.For(operation);
        var charged = state.GetChargedCost();
        var limits = budget.Limits;
        if (charged.Observations > limits.Observations - cost.Observations
            || charged.Proposals > limits.Proposals - cost.Proposals
            || charged.AcceptedRevisions > limits.AcceptedRevisions - cost.AcceptedRevisions)
        {
            throw new StoreException(AgentErrorCode.BudgetExhausted);
        }

        return new AgentReservation
        {
            ReservationId = Guid.NewGuid(),
            Operation = operation,
            Cost = cost,
            CreatedAt = now,
        };
    }

    private static AgentRunState RecordDecision(
        AgentRunState state, AgentOperation operation, Guid revisionId, DateTimeOffset now,
        string? rationale = null, IReadOnlyList<string>? evidenceHashes = null, AgentErrorCode? refusalCode = null)
    {
        var decision = new AgentRunDecision
        {
            Operation = operation,
            RevisionId = revisionId,
            CurrentRevisionId = state.CurrentRevisionId,
            RecordedAt = now,
            Rationale = rationale,
            RefusalCode = refusalCode,
            EvidenceHashes = evidenceHashes ?? [],
        };
        return state with { Decisions = [.. state.Decisions, decision] };
    }

    private static bool IsValidRevision(AgentDeckRevision revision) =>
        revision.RevisionId != Guid.Empty && revision.Entries is not null && !string.IsNullOrWhiteSpace(revision.DeckHash);

    internal static Guid InitialRevisionId(AgentRunState state) => state.InitialRevisionId ?? state.CurrentRevisionId;

    private AgentRunState StoreRevision(string runDirectory, AgentRunState state, AgentDeckRevision revision)
    {
        var hash = WriteBlob(runDirectory, JsonSerializer.SerializeToElement(revision, JsonOptions));
        var revisions = new Dictionary<Guid, string>(state.RevisionHashes)
        {
            [revision.RevisionId] = hash,
        };
        return state with
        {
            InitialRevisionId = InitialRevisionId(state),
            RevisionHashes = revisions,
            BlobHashes = [.. state.BlobHashes, hash],
        };
    }

    private static AgentComboInventory? ReadLatestComboInventory(
        string runDirectory,
        AgentRunState state,
        AgentDeckRevision revision) =>
        ReadLatestComboEvidence(runDirectory, state, revision)?.Result;

    private static IEnumerable<(Guid Id, JsonElement Root)> ReadEvidenceBlobs(
        string directory, IReadOnlyList<string> hashes, Func<Guid, bool> accept, bool requireComboInventory = false)
    {
        foreach (var hash in hashes)
        {
            var bytes = ReadVerifiedBlob(BlobPath(directory, hash), hash);
            if (bytes is null)
            {
                continue;
            }

            using var document = JsonDocument.Parse(bytes);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || (requireComboInventory && !root.TryGetProperty("comboInventory", out _))
                || !root.TryGetProperty("evidenceId", out var evidenceId)
                || evidenceId.ValueKind != JsonValueKind.String
                || !evidenceId.TryGetGuid(out var id) || !accept(id))
            {
                continue;
            }

            yield return (id, root);
        }
    }

    private static AgentEvidence<AgentComboInventory>? ReadLatestComboEvidence(
        string runDirectory, AgentRunState state, AgentDeckRevision revision)
    {
        var observations = state.Reservations.Where(reservation => reservation.Operation == AgentOperation.Observe
                && reservation.Status is AgentReservationStatus.Succeeded or AgentReservationStatus.Failed)
            .Select(reservation => reservation.ReservationId).ToHashSet();
        if (observations.Count == 0)
        {
            return null;
        }

        AgentEvidence<JsonElement>? latest = null;
        foreach (var (_, blob) in ReadEvidenceBlobs(runDirectory, state.BlobHashes, observations.Contains, requireComboInventory: true))
        {
            var evidence = blob.Deserialize<AgentEvidence<JsonElement>>(JsonOptions);
            if (evidence is { Provider: AgentProvider.Spellbook, ComboInventory.MatchesDeckRevision: true }
                && evidence.DeckRevisionId == revision.RevisionId && evidence.IntentRevisionId == revision.IntentRevisionId
                && (evidence.DeckHash is null || evidence.DeckHash == revision.DeckHash)
                && (latest is null || evidence.ObservedAt >= latest.ObservedAt))
            {
                latest = evidence;
            }
        }

        return latest is
        {
            Freshness: AgentEvidenceFreshness.Fresh,
            Status: AgentEvidenceStatus.Available or AgentEvidenceStatus.Partial or AgentEvidenceStatus.NoData,
            ComboInventory: { } inventory
        }
            ? AgentPackageEvidence.FromObservation(latest, inventory)
            : null;
    }

    internal static AgentDeckRevision? LoadRevision(string runDirectory, AgentRunState state, Guid revisionId,
        Func<string, byte[]>? readBytes = null)
    {
        if (!state.RevisionHashes.TryGetValue(revisionId, out var hash))
        {
            if (revisionId == InitialRevisionId(state))
            {
                return null;
            }

            throw new StoreException(AgentErrorCode.RevisionNotFound);
        }

        var bytes = ReadVerifiedBlob(BlobPath(runDirectory, hash), hash, readBytes)
            ?? throw new StoreException(AgentErrorCode.StateCorrupt);
        var revision = JsonSerializer.Deserialize<AgentDeckRevision>(bytes, JsonOptions);
        return revision is not null && revision.RevisionId == revisionId && IsValidRevision(revision)
            ? revision
            : throw new StoreException(AgentErrorCode.StateCorrupt);
    }

    private AgentRunStoreResult<T> WithRun<T>(string runId, Func<string, Guid, AgentRunStoreResult<T>> action)
    {
        if (!Guid.TryParseExact(runId, "D", out var id)
            || id == Guid.Empty
            || !string.Equals(runId, id.ToString("D"), StringComparison.OrdinalIgnoreCase))
        {
            return AgentRunStoreResult<T>.Failure(AgentErrorCode.PathTraversal);
        }

        var root = AgentRunRootRules.Normalize(_runRoot);
        if (root is null || !AgentRunRootRules.IsAcceptedVolume(_rootProbe.GetVolume(root)))
        {
            return AgentRunStoreResult<T>.Failure(AgentErrorCode.RunRootRejected);
        }

        try
        {
            var runDirectory = ResolveRunDirectory(root, id);
            if (!OperatingSystem.IsWindows())
            {
                ChildPath(runDirectory, "blobs", storeDirectory: true);
            }

            return action(runDirectory, id);
        }
        catch (StoreException exception)
        {
            return AgentRunStoreResult<T>.Failure(exception.Error);
        }
        catch (JsonException)
        {
            return AgentRunStoreResult<T>.Failure(AgentErrorCode.StateCorrupt);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return AgentRunStoreResult<T>.Failure(AgentErrorCode.RunStorageFailure);
        }
    }

    internal static string ResolveRunsDirectory(string normalizedRoot)
    {
        var checkedRoot = AgentRunRootRules.WalkRootComponents(normalizedRoot);
        return ChildPath(checkedRoot, "agent-runs", storeDirectory: true);
    }

    internal static string ResolveRunDirectory(string normalizedRoot, Guid runId) =>
        ChildPath(ResolveRunsDirectory(normalizedRoot), runId.ToString("D"), storeDirectory: true);

    internal static string? NormalizeRunRoot(string? root)
    {
        if (string.IsNullOrWhiteSpace(root)
            // Why: On Windows, .NET treats a separator followed by ? as fully qualified, and \??\ is a device prefix
            // that reaches drives and network shares. Rejected on every platform, like two leading separators.
            || (root.Length >= 2 && IsSeparator(root[0]) && (IsSeparator(root[1]) || root[1] == '?'))
            || !Path.IsPathFullyQualified(root)
            || root.Split(['/', '\\']).Contains(".."))
        {
            return null;
        }

        try
        {
            return Path.GetFullPath(root);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    private static bool IsSeparator(char character) => character is '/' or '\\';

    internal static string ChildPath(string parent, string name, bool storeDirectory = false)
    {
        if (name.Length == 0 || name is "." or ".." || name.Any(IsSeparator) || Path.IsPathRooted(name))
        {
            throw new StoreException(AgentErrorCode.PathTraversal);
        }

        var path = Path.GetFullPath(Path.Combine(parent, name));
        if (!string.Equals(Path.GetDirectoryName(path), Path.TrimEndingDirectorySeparator(parent), StringComparison.Ordinal))
        {
            throw new StoreException(AgentErrorCode.PathTraversal);
        }

        if (GetAttributes(path) is { } attributes)
        {
            if ((attributes & FileAttributes.ReparsePoint) != 0)
            {
                throw new StoreException(AgentErrorCode.PathTraversal);
            }

            if (storeDirectory && !OperatingSystem.IsWindows() && (attributes & FileAttributes.Directory) != 0
                && (File.GetUnixFileMode(path) & GroupOrOtherMode) != 0)
            {
                throw new StoreException(AgentErrorCode.RunRootRejected);
            }
        }

        return path;
    }

    internal static FileAttributes? GetAttributes(string path)
    {
        try
        {
            return File.GetAttributes(path);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    private static void CreateRunDirectory(string runDirectory)
    {
        if (!OperatingSystem.IsWindows())
        {
            CreateStoreDirectory(Path.GetDirectoryName(runDirectory)!);
            CreateStoreDirectory(runDirectory);
            return;
        }

        if (Directory.Exists(runDirectory))
        {
            return;
        }

        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var user = identity.User ?? throw new StoreException(AgentErrorCode.RunStorageFailure);
            var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
            var security = new DirectorySecurity();
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            const InheritanceFlags inheritance = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
            security.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.FullControl, inheritance,
                PropagationFlags.None, AccessControlType.Allow));
            security.AddAccessRule(new FileSystemAccessRule(system, FileSystemRights.FullControl, inheritance,
                PropagationFlags.None, AccessControlType.Allow));

            Directory.CreateDirectory(Path.GetDirectoryName(runDirectory)!);
            new DirectoryInfo(runDirectory).Create(security);
        }
        catch (Exception exception) when (exception is SecurityException or NotSupportedException)
        {
            throw new StoreException(AgentErrorCode.RunStorageFailure);
        }
    }

    private static void CreateStoreDirectory(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(path);
            return;
        }

        Directory.CreateDirectory(path, PrivateDirectoryMode);

        // Why: A directory created concurrently keeps its original permissions.
        ChildPath(Path.GetDirectoryName(path)!, Path.GetFileName(path), storeDirectory: true);
    }

    private static FileStream OpenStoreFile(string path, FileMode mode, FileAccess access)
    {
        if (OperatingSystem.IsWindows())
        {
            return new FileStream(path, mode, access, FileShare.None);
        }

        return new FileStream(path, new FileStreamOptions
        {
            Mode = mode,
            Access = access,
            Share = FileShare.None,
            UnixCreateMode = PrivateFileMode,
        });
    }

    private FileStream AcquireLock(string runDirectory)
    {
        var path = ChildPath(runDirectory, "run.lock");
        return RetryIo(() => OpenStoreFile(path, FileMode.OpenOrCreate, FileAccess.ReadWrite), sharingOnly: false);
    }

    private static AgentRunState? RecoverAndReadState(string runDirectory, Guid runId)
    {
        foreach (var path in Directory.EnumerateFiles(runDirectory, StateFileName + TempSuffix + "*"))
        {
            File.Delete(ChildPath(runDirectory, Path.GetFileName(path)));
        }

        var blobDirectory = ChildPath(runDirectory, "blobs");
        if (Directory.Exists(blobDirectory))
        {
            const string blobTempSuffix = ".json" + TempSuffix;
            foreach (var path in Directory.EnumerateFiles(blobDirectory, "*" + blobTempSuffix + "*"))
            {
                var fileName = Path.GetFileName(path);
                var suffixIndex = fileName.IndexOf(blobTempSuffix, StringComparison.Ordinal);
                if (suffixIndex >= 0 && IsHash(fileName[..suffixIndex])
                    && Guid.TryParseExact(fileName[(suffixIndex + blobTempSuffix.Length)..], "D", out _))
                {
                    File.Delete(ChildPath(blobDirectory, fileName));
                }
            }
        }

        return ReadCommittedState(runDirectory, runId);
    }

    internal static AgentRunState? ReadCommittedState(string runDirectory, Guid runId, bool verifyReferences = true,
        Func<string, byte[]>? readBytes = null)
    {
        var statePath = ChildPath(runDirectory, StateFileName);
        if (GetAttributes(statePath) is null)
        {
            return null;
        }

        using var document = JsonDocument.Parse((readBytes ?? ReadSharedBytes)(statePath));
        var envelope = document.RootElement;
        if (envelope.ValueKind != JsonValueKind.Object
            || !envelope.TryGetProperty("sha256", out var hash)
            || hash.ValueKind != JsonValueKind.String
            || !envelope.TryGetProperty("payload", out var payload)
            || payload.ValueKind != JsonValueKind.Object
            || !string.Equals(hash.GetString(), AgentHash.Sha256(Canonicalize(payload)), StringComparison.Ordinal))
        {
            throw new StoreException(AgentErrorCode.StateCorrupt);
        }

        if (HasUnsupportedSchema(payload)
            || (payload.TryGetProperty("runSpec", out var runSpec)
                && runSpec.ValueKind == JsonValueKind.Object && HasUnsupportedSchema(runSpec)))
        {
            throw new StoreException(AgentErrorCode.StateCorrupt) { UnsupportedSchema = true };
        }

        var state = payload.Deserialize<AgentRunState>(JsonOptions);
        if (!IsValidState(state, runId))
        {
            throw new StoreException(AgentErrorCode.StateCorrupt);
        }

        if (verifyReferences)
        {
            VerifyReferences(runDirectory, state.BlobHashes, readBytes);
        }

        return state;
    }

    internal static bool IsValidState([NotNullWhen(true)] AgentRunState? state, Guid runId, bool creating = false)
    {
        if (state is not
            {
                SchemaVersion: 1 or 2,
                RunSpec: { Authorization.Budget.Limits: not null } spec,
                BlobHashes: { } hashes,
                CatalogExtensionHashes: { } extensions,
                Reservations: not null,
                Decisions: not null,
                RevisionHashes: { } revisions,
                IntentRevisions: not null,
                ObservationHealth: not null,
                ObservationCache: { } observationCache,
            }
            || state.RunId != runId
            || spec.RunId != runId)
        {
            return false;
        }

        if (!spec.HasValidSchema() || !HasValidRulingSaves(state))
        {
            return false;
        }

        var hashSet = new HashSet<string>(hashes, StringComparer.Ordinal);
        return extensions.All(hashSet.Contains)
            && state.CurrentRevisionId != Guid.Empty
            && state.Runtime?.ValueKind != JsonValueKind.Undefined
            && hashes.All(IsHash)
            && revisions.Values.All(hashSet.Contains)
            && observationCache.Values.All(hashSet.Contains)
            && IsValidAnalyzeLineage(state, creating);
    }

    private static bool HasValidRulingSaves(AgentRunState state)
    {
        if (state.RulingSaves is null)
        {
            return state.SchemaVersion == 1;
        }

        var ids = new HashSet<Guid>();
        return state.SchemaVersion == 2 && state.RulingSaves.Count > 0
            && state.RulingSaves.All(record => record is not null && record.SaveId != Guid.Empty
                && ids.Add(record.SaveId) && Enum.IsDefined(record.Scope) && Enum.IsDefined(record.Outcome)
                && record.CardName is not null && record.Reason is not null
                && record.RolesAdded is not null && record.RolesRemoved is not null);
    }

    private AgentRunStoreResult<AgentRunState> CommitState(
        string runDirectory,
        AgentRunState next,
        IReadOnlyList<JsonElement>? blobs,
        bool replace)
    {
        var hashes = new HashSet<string>(next.BlobHashes, StringComparer.Ordinal);
        if (blobs is not null)
        {
            foreach (var blob in blobs)
            {
                hashes.Add(WriteBlob(runDirectory, blob));
            }
        }

        var committed = next with
        {
            SchemaVersion = next.RulingSaves is { Count: > 0 } ? 2 : 1,
            BlobHashes = hashes.Order(StringComparer.Ordinal).ToArray(),
            UpdatedAt = _timeProvider.GetUtcNow()
        };
        VerifyReferences(runDirectory, committed.BlobHashes);
        var payload = Canonicalize(JsonSerializer.SerializeToElement(committed, JsonOptions));
        using var envelope = new MemoryStream();
        using (var writer = new Utf8JsonWriter(envelope))
        {
            writer.WriteStartObject();
            writer.WriteString("sha256", AgentHash.Sha256(payload));
            writer.WritePropertyName("payload");
            writer.WriteRawValue(payload);
            writer.WriteEndObject();
        }

        WriteAtomically(ChildPath(runDirectory, StateFileName), envelope.ToArray(), replace);
        return AgentRunStoreResult<AgentRunState>.Success(committed);
    }

    private string WriteBlob(string runDirectory, JsonElement blob)
    {
        var bytes = Canonicalize(blob);
        var hash = AgentHash.Sha256(bytes);
        var path = BlobPath(runDirectory, hash);
        if (ReadVerifiedBlob(path, hash) is null)
        {
            CreateStoreDirectory(Path.GetDirectoryName(path)!);
            WriteAtomically(path, bytes, replace: false);
        }

        return hash;
    }

    private static bool HasUnsupportedSchema(JsonElement payload) =>
        payload.TryGetProperty("schemaVersion", out var version)
        && version.ValueKind == JsonValueKind.Number
        && (!version.TryGetDecimal(out var number) || number is not (1 or 2));

    private static void VerifyReferences(string runDirectory, IReadOnlyList<string> hashes,
        Func<string, byte[]>? readBytes = null)
    {
        foreach (var hash in hashes)
        {
            if (ReadVerifiedBlob(BlobPath(runDirectory, hash), hash, readBytes) is null)
            {
                throw new StoreException(AgentErrorCode.StateCorrupt);
            }
        }
    }

    internal static string BlobPath(string runDirectory, string hash) =>
        ChildPath(ChildPath(runDirectory, "blobs"), hash + ".json");

    // Why: Delete sharing lets the writer use File.Replace while a reader has the file open.
    internal static byte[] ReadSharedBytes(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        return bytes.ToArray();
    }

    internal static byte[]? ReadVerifiedBlob(string path, string hash, Func<string, byte[]>? readBytes = null)
    {
        if (GetAttributes(path) is null)
        {
            return null;
        }

        var bytes = (readBytes ?? ReadSharedBytes)(path);
        if (!string.Equals(hash, AgentHash.Sha256(bytes), StringComparison.Ordinal))
        {
            throw new StoreException(AgentErrorCode.StateCorrupt);
        }

        return bytes;
    }

    private void WriteAtomically(string path, byte[] bytes, bool replace)
    {
        var temp = ChildPath(Path.GetDirectoryName(path)!, Path.GetFileName(path) + TempSuffix + Guid.NewGuid().ToString("D"));
        var created = false;
        try
        {
            using (var stream = OpenStoreFile(temp, FileMode.CreateNew, FileAccess.Write))
            {
                created = true;
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }

            if (replace)
            {
                RetryIo(() =>
                {
                    File.Replace(temp, path, null);
                    return true;
                }, sharingOnly: true);
            }
            else
            {
                File.Move(temp, path);
            }

            created = false;
        }
        finally
        {
            if (created)
            {
                try
                {
                    File.Delete(temp);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    // Preserve the original error. An interrupted state write is removed on open.
                }
            }
        }
    }

    private T RetryIo<T>(Func<T> action, bool sharingOnly)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return action();
            }
            catch (IOException exception) when (IsSharingViolation(exception) || (!sharingOnly && !OperatingSystem.IsWindows()))
            {
                if (attempt == _retryCount)
                {
                    throw new StoreException(AgentErrorCode.RunLocked);
                }

                Thread.Sleep(_retryDelay);
            }
        }
    }

    private static bool IsSharingViolation(IOException exception) =>
        exception.HResult is unchecked((int)0x80070020) or unchecked((int)0x80070021);

    internal static bool IsHash(string? hash) =>
        hash is { Length: 64 } && hash.All(character => character is >= '0' and <= '9' or >= 'a' and <= 'f');

    internal static byte[] Canonicalize(JsonElement element)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            WriteCanonical(writer, element);
        }

        return buffer.ToArray();
    }

    private static void WriteCanonical(Utf8JsonWriter writer, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var property in element.EnumerateObject().OrderBy(property => property.Name, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(property.Name);
                    WriteCanonical(writer, property.Value);
                }

                writer.WriteEndObject();
                break;

            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray())
                {
                    WriteCanonical(writer, item);
                }

                writer.WriteEndArray();
                break;

            default:
                element.WriteTo(writer);
                break;
        }
    }

    internal sealed class StoreException(AgentErrorCode error) : Exception
    {
        public AgentErrorCode Error { get; } = error;
        internal bool UnsupportedSchema { get; init; }
    }
}
