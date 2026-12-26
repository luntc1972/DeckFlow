using System.Collections.Concurrent;
using System.Text.Json;
using DeckFlow.Core.Agent.Workbench;

namespace DeckFlow.Core.Agent;

/// <summary>Reads committed agent runs without taking a run lock or modifying the store.</summary>
public sealed class AgentRunStoreReader
{
    private const int CatalogCacheLimit = 4096;
    private const string UnsupportedFormatDetail = "A different DeckFlow build wrote this run.";

    private readonly ConcurrentDictionary<string, JsonElement> _catalogBlobs = new(StringComparer.Ordinal);
    private readonly string? _runRoot;
    private readonly IAgentRunRootProbe _rootProbe;
    private readonly TimeProvider _timeProvider;
    private readonly Func<string, byte[]> _readBytes;
    private readonly int _retryCount;
    private readonly TimeSpan _retryDelay;

    /// <summary>Creates a reader for the configured agent run root.</summary>
    /// <param name="runRoot">The configured root directory.</param>
    /// <param name="rootProbe">Classifies the root volume.</param>
    /// <param name="timeProvider">The time provider supplied by the caller.</param>
    /// <param name="retryCount">The number of retries after the first read attempt.</param>
    /// <param name="retryDelay">The time between retries.</param>
    public AgentRunStoreReader(string? runRoot, IAgentRunRootProbe rootProbe, TimeProvider timeProvider,
        int retryCount = 4, TimeSpan? retryDelay = null)
        : this(runRoot, rootProbe, timeProvider, AgentRunStore.ReadSharedBytes, retryCount, retryDelay)
    {
    }

    internal AgentRunStoreReader(string? runRoot, IAgentRunRootProbe rootProbe, TimeProvider timeProvider,
        Func<string, byte[]> readBytes, int retryCount = 4, TimeSpan? retryDelay = null)
    {
        ArgumentNullException.ThrowIfNull(rootProbe);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(readBytes);
        ArgumentOutOfRangeException.ThrowIfNegative(retryCount);
        var delay = retryDelay ?? TimeSpan.FromMilliseconds(40);
        ArgumentOutOfRangeException.ThrowIfLessThan(delay, TimeSpan.Zero, nameof(retryDelay));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(delay, TimeSpan.FromMilliseconds(int.MaxValue), nameof(retryDelay));

        _runRoot = runRoot;
        _rootProbe = rootProbe;
        _timeProvider = timeProvider;
        _readBytes = readBytes;
        _retryCount = retryCount;
        _retryDelay = delay;
    }

    /// <summary>Lists summaries of committed runs and reports folders that could not be read as runs.</summary>
    public AgentRunListing ListRuns()
    {
        var (status, root, runsDirectory, _) = ResolveReadRoot();
        if (runsDirectory is null)
        {
            return new AgentRunListing { Status = status };
        }

        string[] folderNames;
        try
        {
            folderNames = Directory.EnumerateDirectories(runsDirectory)
                .Select(path => Path.GetFileName(path))
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new AgentRunListing { Status = AgentRunReadStatus.Unreadable };
        }

        var runs = new List<AgentRunSummary>();
        var skipped = new List<AgentRunFolderSkip>();

        foreach (var folderName in folderNames)
        {
            var reason = ReadSummary(root!, folderName, runs);
            if (reason is not null)
            {
                skipped.Add(new AgentRunFolderSkip { FolderName = folderName, Reason = reason });
            }
        }

        return new AgentRunListing
        {
            Status = AgentRunReadStatus.Ok,
            Runs = runs.OrderByDescending(run => run.LastActivity)
                .ThenBy(run => run.RunId.ToString("D"), StringComparer.Ordinal)
                .ToArray(),
            Skipped = skipped.ToArray(),
        };
    }

    /// <summary>Reads the committed state of a run.</summary>
    public AgentRunRead<AgentRunState> ReadRun(Guid runId) => CaptureRun(runId, out _);

    /// <summary>Reads the outcome of a finalized run from its committed state and finish evidence.</summary>
    public AgentRunRead<AgentRunOutcome> ReadOutcome(Guid runId)
    {
        // Blobs are published by hash before the atomic state replacement. Verify the references in that captured state.
        var read = CaptureRun(runId, out var directory, verifyReferences: true);
        if (read.Value is not { Finalization: not null } state)
        {
            return new()
            {
                Status = read.Value is null ? read.Status : AgentRunReadStatus.NotFound,
                ReadAt = read.ReadAt,
                Detail = read.Detail
            };
        }

        try
        {
            var store = new AgentRunStore(_runRoot, _rootProbe, _timeProvider);
            var outcome = store.BuildOutcome(directory!, state, inventory: null, evaluateBuildDeck: null,
                readRequiredFinishEvidence: hash => LoadRevisionArtifact<AgentEvaluationResult>(directory!, hash));
            return new()
            {
                Status = AgentRunReadStatus.Ok,
                Value = outcome,
                ReadAt = read.ReadAt
            };
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return new()
            {
                Status = AgentRunReadStatus.Unreadable,
                ReadAt = read.ReadAt,
                Detail = OutcomeReadError(exception).ToString()
            };
        }
    }

    /// <summary>Reads the names in a run's committed card catalog.</summary>
    public AgentRunRead<IReadOnlyDictionary<Guid, string>> ReadCardNames(Guid runId)
    {
        var read = CaptureRun(runId, out var runDirectory);
        if (read.Value is not { } state)
        {
            return new() { Status = read.Status, ReadAt = read.ReadAt, Detail = read.Detail };
        }

        var (names, detail) = ReadNames(state, runDirectory!, catalogNames => catalogNames);
        return new()
        {
            Status = names is null ? AgentRunReadStatus.Unreadable : AgentRunReadStatus.Ok,
            Value = names,
            ReadAt = read.ReadAt,
            Detail = detail,
        };
    }

    /// <summary>Reads a stored deck revision.</summary>
    public AgentRunRead<AgentDeckRevision> ReadRevision(Guid runId, Guid revisionId) =>
        ReadCaptured<AgentDeckRevision>(runId, (state, directory) => LoadRequestedRevision(directory, state, revisionId));

    /// <summary>Reads stored revisions in creation order with their selected lineage and apply rationales.</summary>
    public AgentRunRead<IReadOnlyList<AgentRunRevisionLineageEntry>> ReadRevisionHistory(Guid runId) =>
        ReadCaptured<IReadOnlyList<AgentRunRevisionLineageEntry>>(runId, (state, directory) =>
        {
            var revisions = state.RevisionHashes.Keys.ToDictionary(id => id,
                id => LoadRevision(directory, state, id)!);
            var lineage = SelectedLineage(state, id => revisions.GetValueOrDefault(id));
            return revisions.Values.OrderBy(revision => revision.CreatedAt).ThenBy(revision => revision.RevisionId)
                .Select(revision => DescribeRevision(state, revision, lineage)).ToArray();
        });

    /// <summary>Reads a stored revision's lineage, decklist and decision evaluation.</summary>
    public AgentRunRead<AgentRunRevisionDetail> ReadRevisionDetail(Guid runId, Guid revisionId) =>
        ReadCaptured<AgentRunRevisionDetail>(runId, (state, directory) =>
        {
            var revision = LoadRequestedRevision(directory, state, revisionId);
            if (revision is null)
            {
                return (null, null);
            }

            var lineage = SelectedLineage(state, id => id == revisionId
                ? revision
                : LoadRevision(directory, state, id));
            var (catalog, detailState, categoryDataAvailable, detail) =
                AgentRunCardCatalog.ReadForRevision(state, hash => ReadCatalogBlob(directory, hash));
            var decklist = revision.Entries.Select(card =>
            {
                var stored = catalog.GetValueOrDefault(card.CardId);
                var fields = detailState == AgentCardDetailState.Unreadable ? null : stored;
                return new AgentRunDeckEntry
                {
                    CardId = card.CardId,
                    Name = detail is null ? stored?.Name : null,
                    Quantity = card.Quantity,
                    Zone = card.Zone,
                    TypeLine = fields?.TypeLine,
                    ManaCost = fields?.ManaCost,
                    Roles = fields?.Roles,
                    Categories = fields?.Categories
                };
            }).OrderBy(card => card.Zone).ThenBy(card => card.Name, StringComparer.Ordinal)
                .ThenBy(card => card.CardId).ToArray();

            var finishHash = LastDecision(state, revisionId, AgentOperation.Finish)?.EvidenceHashes.FirstOrDefault();
            var applyHash = LastDecision(state, revisionId, AgentOperation.Apply)?.EvidenceHashes.FirstOrDefault();
            return (new AgentRunRevisionDetail
            {
                Lineage = DescribeRevision(state, revision, lineage),
                Decklist = decklist,
                CardDetailState = detailState,
                CategoryDataAvailable = categoryDataAvailable,
                Evaluation = finishHash is not null
                    ? LoadRevisionArtifact<AgentEvaluationResult>(directory, finishHash)
                    : applyHash is not null
                        ? LoadRevisionArtifact<AgentRevisionPreview>(directory, applyHash).Evaluation
                        : null
            }, detail);
        });

    /// <summary>Reads stored proposals and their decision status in candidate creation order.</summary>
    public AgentRunRead<IReadOnlyList<AgentStoredProposal>> ReadProposals(Guid runId) =>
        ReadCaptured<IReadOnlyList<AgentStoredProposal>>(runId, (state, directory) =>
            state.RevisionPreviews.Select(entry =>
            {
                var preview = LoadRevisionArtifact<AgentRevisionPreview>(directory, entry.Value);
                if (preview.Changes is null || preview.Baseline is null || preview.Candidate?.Revision is null || preview.Evaluation is null)
                {
                    throw new AgentRunStore.StoreException(AgentErrorCode.StateCorrupt);
                }

                // Why: DecideRevisionPreview can re-store the artifact under a new hash. The candidate revision ID stays the same.
                var decision = state.Decisions.LastOrDefault(recorded =>
                    recorded.RevisionId == preview.Candidate.Revision.RevisionId &&
                    recorded.Operation is AgentOperation.Apply or AgentOperation.Reject);
                var status = decision?.Operation switch
                {
                    AgentOperation.Apply => AgentStoredProposalStatus.Applied,
                    AgentOperation.Reject => AgentStoredProposalStatus.Rejected,
                    _ when state.Finalization is null && preview.Changes.BaseRevisionId == state.CurrentRevisionId =>
                        AgentStoredProposalStatus.Pending,
                    _ => AgentStoredProposalStatus.Superseded
                };
                return new AgentStoredProposal
                {
                    PreviewId = entry.Key,
                    BlobHash = entry.Value,
                    Preview = preview,
                    Status = status,
                    Decision = decision
                };
            }).OrderBy(proposal => proposal.Preview.Candidate.Revision.CreatedAt)
                .ThenBy(proposal => proposal.PreviewId, StringComparer.Ordinal).ToArray());

    /// <summary>Reads a stored proposal by its preview identifier.</summary>
    public AgentRunRead<AgentStoredProposal> ReadProposal(Guid runId, string previewId)
    {
        if (!AgentPreviewId.TryParse(previewId, out _))
        {
            return new() { Status = AgentRunReadStatus.NotFound, ReadAt = _timeProvider.GetUtcNow() };
        }

        var read = ReadProposals(runId);
        if (read.Value is not { } proposals)
        {
            return new() { Status = read.Status, ReadAt = read.ReadAt, Detail = read.Detail };
        }

        var proposal = proposals.FirstOrDefault(entry => entry.PreviewId == previewId);
        return new()
        {
            Status = proposal is null ? AgentRunReadStatus.NotFound : AgentRunReadStatus.Ok,
            Value = proposal,
            ReadAt = read.ReadAt
        };
    }

    private AgentRunRead<T> ReadCaptured<T>(Guid runId, Func<AgentRunState, string, T?> project) where T : class =>
        ReadCaptured<T>(runId, (state, directory) => (project(state, directory), null));

    private AgentRunRead<T> ReadCaptured<T>(Guid runId, Func<AgentRunState, string, (T? Value, string? Detail)> project)
        where T : class
    {
        var read = CaptureRun(runId, out var directory);
        if (read.Value is not { } state)
        {
            return new() { Status = read.Status, ReadAt = read.ReadAt, Detail = read.Detail };
        }

        try
        {
            var (value, detail) = project(state, directory!);
            return new()
            {
                Status = value is null ? AgentRunReadStatus.NotFound : AgentRunReadStatus.Ok,
                Value = value,
                ReadAt = read.ReadAt,
                Detail = detail
            };
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return new() { Status = AgentRunReadStatus.Unreadable, ReadAt = read.ReadAt, Detail = exception.GetType().Name };
        }
    }

    private AgentDeckRevision? LoadRevision(string directory, AgentRunState state, Guid revisionId) =>
        Retry(() => AgentRunStore.LoadRevision(directory, state, revisionId, _readBytes));

    private T LoadRevisionArtifact<T>(string directory, string hash)
        where T : class =>
        Retry(() => JsonSerializer.Deserialize<T>(ReadBlobBytes(directory, hash), AgentRunStore.JsonOptions)
            ?? throw new AgentRunStore.StoreException(AgentErrorCode.StateCorrupt));

    private byte[] ReadBlobBytes(string directory, string hash) =>
        AgentRunStore.ReadVerifiedBlob(AgentRunStore.BlobPath(directory, hash), hash, _readBytes)
        ?? throw new AgentRunStore.StoreException(AgentErrorCode.StateCorrupt);

    private AgentDeckRevision? LoadRequestedRevision(string directory, AgentRunState state, Guid revisionId)
    {
        try
        {
            return LoadRevision(directory, state, revisionId);
        }
        catch (AgentRunStore.StoreException exception) when (exception.Error == AgentErrorCode.RevisionNotFound)
        {
            return null;
        }
    }

    private static HashSet<Guid> SelectedLineage(AgentRunState state, Func<Guid, AgentDeckRevision?> load)
    {
        var lineage = new HashSet<Guid>();
        Guid? revisionId = state.Finalization?.SelectedRevisionId ?? state.CurrentRevisionId;
        while (revisionId is { } id && lineage.Add(id))
        {
            revisionId = load(id)?.BaseRevisionId;
        }

        return lineage;
    }

    private static AgentRunRevisionLineageEntry DescribeRevision(
        AgentRunState state, AgentDeckRevision revision, HashSet<Guid> lineage) => new()
        {
            RevisionId = revision.RevisionId,
            ParentRevisionId = revision.BaseRevisionId,
            CreatedAt = revision.CreatedAt,
            IsInSelectedLineage = lineage.Contains(revision.RevisionId),
            Rationale = LastDecision(state, revision.RevisionId, AgentOperation.Apply)?.Rationale
        };

    private static AgentRunDecision? LastDecision(AgentRunState state, Guid revisionId, AgentOperation operation) =>
        state.Decisions.LastOrDefault(decision => decision.Operation == operation && decision.RevisionId == revisionId);

    private (AgentRunReadStatus Status, string? Root, string? RunsDirectory, string? Detail) ResolveReadRoot(bool includeErrorCode = false)
    {
        var root = AgentRunRootRules.Normalize(_runRoot);
        if (root is null || !AgentRunRootRules.IsAcceptedVolume(_rootProbe.GetVolume(root)))
        {
            return (AgentRunReadStatus.RunRootRejected, null, null, includeErrorCode ? nameof(AgentErrorCode.RunRootRejected) : null);
        }

        try
        {
            var runsDirectory = AgentRunStore.ResolveRunsDirectory(root);
            return AgentRunStore.GetAttributes(runsDirectory) switch
            {
                null => (AgentRunReadStatus.Ok, root, null, null),
                { } attributes when (attributes & FileAttributes.Directory) != 0 => (AgentRunReadStatus.Ok, root, runsDirectory, null),
                _ => (AgentRunReadStatus.Unreadable, null, null, includeErrorCode ? nameof(AgentErrorCode.StateMissing) : null),
            };
        }
        catch (AgentRunStore.StoreException exception)
        {
            return (AgentRunReadStatus.RunRootRejected, null, null, includeErrorCode ? exception.Error.ToString() : exception.GetType().Name);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return (AgentRunReadStatus.Unreadable, null, null, includeErrorCode ? nameof(AgentErrorCode.RunStorageFailure) : exception.GetType().Name);
        }
    }

    private AgentRunRead<AgentRunState> CaptureRun(Guid runId, out string? runDirectory, bool verifyReferences = false)
    {
        var readAt = _timeProvider.GetUtcNow();
        runDirectory = null;
        if (runId == Guid.Empty)
        {
            return new()
            {
                Status = AgentRunReadStatus.NotFound,
                ReadAt = readAt,
                Detail = verifyReferences ? nameof(AgentErrorCode.PathTraversal) : null
            };
        }

        var (status, root, runsDirectory, detail) = ResolveReadRoot(includeErrorCode: verifyReferences);
        if (runsDirectory is null)
        {
            return new()
            {
                Status = status == AgentRunReadStatus.Ok ? AgentRunReadStatus.NotFound : status,
                ReadAt = readAt,
                Detail = detail ?? (verifyReferences ? nameof(AgentErrorCode.StateMissing) : null),
            };
        }

        try
        {
            var state = CaptureState(root!, runId, out runDirectory, verifyReferences);
            if (runDirectory is null)
            {
                return new()
                {
                    Status = AgentRunReadStatus.NotFound,
                    ReadAt = readAt,
                    Detail = verifyReferences ? nameof(AgentErrorCode.StateMissing) : null
                };
            }

            return state is null
                ? new()
                {
                    Status = AgentRunReadStatus.Unreadable,
                    ReadAt = readAt,
                    Detail = verifyReferences ? nameof(AgentErrorCode.StateMissing) : "state.json missing"
                }
                : new() { Status = AgentRunReadStatus.Ok, Value = state, ReadAt = readAt };
        }
        catch (AgentRunStore.StoreException exception) when (exception.UnsupportedSchema)
        {
            return new()
            {
                Status = AgentRunReadStatus.UnsupportedFormat,
                ReadAt = readAt,
                Detail = verifyReferences ? exception.Error.ToString() : UnsupportedFormatDetail
            };
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return new()
            {
                Status = AgentRunReadStatus.Unreadable,
                ReadAt = readAt,
                Detail = verifyReferences ? OutcomeReadError(exception).ToString() : exception.GetType().Name
            };
        }
    }

    private static AgentErrorCode OutcomeReadError(Exception exception) => exception switch
    {
        AgentRunStore.StoreException storeException => storeException.Error,
        IOException or UnauthorizedAccessException => AgentErrorCode.RunStorageFailure,
        _ => AgentErrorCode.StateCorrupt
    };

    private AgentRunState? CaptureState(string root, Guid runId, out string? runDirectory, bool verifyReferences = false)
    {
        var directory = AgentRunStore.ResolveRunDirectory(root, runId);
        runDirectory = AgentRunStore.GetAttributes(directory) is null ? null : directory;
        if (verifyReferences && !OperatingSystem.IsWindows())
        {
            AgentRunStore.ChildPath(directory, "blobs", storeDirectory: true);
        }

        // Why: A second state read could see a catalog extension committed in between, mixing two commits.
        if (runDirectory is null)
        {
            return null;
        }

        var state = Retry(
            () => AgentRunStore.ReadCommittedState(directory, runId, verifyReferences, readBytes: _readBytes),
            retryMissing: () => AgentRunStore.GetAttributes(directory) is not null);
        if (state is null && AgentRunStore.GetAttributes(directory) is null)
        {
            runDirectory = null;
        }

        return state;
    }

    private T Retry<T>(Func<T> read, Func<bool>? retryMissing = null)
    {
        // Why: D-10 and research spike S1 found FileNotFound and 0x80070020 during File.Replace, while committed content is never torn.
        for (var remaining = _retryCount; ; remaining--)
        {
            try
            {
                var value = read();
                if (value is not null || remaining == 0 || retryMissing?.Invoke() != true)
                {
                    return value;
                }
            }
            catch (Exception exception) when (remaining > 0 && exception is
                (IOException or UnauthorizedAccessException or JsonException or InvalidOperationException
                or NullReferenceException or AgentRunStore.StoreException
                { Error: AgentErrorCode.StateCorrupt, UnsupportedSchema: false }))
            {
                // Retry the same read against the captured state when reading a blob.
            }

            Thread.Sleep(_retryDelay);
        }
    }

    private (T? Value, string? Detail) ReadNames<T>(AgentRunState state, string runDirectory,
        Func<IReadOnlyDictionary<Guid, string>, T?> project) where T : class
    {
        try
        {
            var catalog = AgentRunCardCatalog.Merge(state, hash => ReadCatalogBlob(runDirectory, hash));
            return catalog is null
                ? (null, "catalog extension invalid")
                : (project(catalog.ToDictionary(entry => entry.Key, entry => entry.Value?.Name ?? throw new JsonException())), null);
        }
        // Catalog content and name projection can fail independently of the run or revision.
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return (null, exception.GetType().Name);
        }
    }

    private JsonElement ReadCatalogBlob(string runDirectory, string hash)
    {
        var blob = _catalogBlobs.GetOrAdd(hash, _ => Retry(() =>
        {
            using var document = JsonDocument.Parse(ReadBlobBytes(runDirectory, hash));
            var element = document.RootElement;
            return element.ValueKind == JsonValueKind.Object && element.TryGetProperty("kind", out var kind)
                && kind.ValueKind == JsonValueKind.String && kind.GetString() == AgentRunCardCatalog.BlobKind
                ? element.Clone()
                : default;
        }));

        if (_catalogBlobs.Count > CatalogCacheLimit)
        {
            _catalogBlobs.Clear();
        }

        return blob;
    }

    private string? ReadSummary(string root, string folderName, List<AgentRunSummary> runs)
    {
        if (!Guid.TryParseExact(folderName, "D", out var id) || id == Guid.Empty)
        {
            return "not a run folder name";
        }

        if (!string.Equals(folderName, id.ToString("D"), StringComparison.Ordinal))
        {
            return "not a canonical run folder name";
        }

        try
        {
            var state = CaptureState(root, id, out var runDirectory);
            if (state is null)
            {
                return "state.json missing";
            }

            var readAt = _timeProvider.GetUtcNow();
            var (commanderNames, _) = ReadNames(state, runDirectory!, names =>
                state.RunSpec.Commanders is { Count: > 0 } commanders
                    ? commanders.OrderBy(commander => commander.Slot)
                        .Where(commander => names.ContainsKey(commander.CardId))
                        .Select(commander => names[commander.CardId])
                        .ToArray()
                    : null);

            var startedAt = state.RunSpec.Authorization.Budget.StartedAt;
            runs.Add(new AgentRunSummary
            {
                RunId = state.RunId,
                Mode = state.RunSpec.Mode,
                Pool = state.RunSpec.Pool.Mode,
                State = AgentRunBudgetRule.GetRunState(state, readAt),
                CommanderNames = commanderNames,
                CurrentRevisionId = state.CurrentRevisionId,
                StartedAt = startedAt == default ? null : startedAt,
                LastActivity = state.UpdatedAt,
            });
            return null;
        }
        catch (AgentRunStore.StoreException exception) when (exception.UnsupportedSchema)
        {
            return UnsupportedFormatDetail;
        }
        // Why: Corrupt content can throw exceptions outside the store's own, and one bad folder must not hide the rest.
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return exception.GetType().Name;
        }
    }
}
