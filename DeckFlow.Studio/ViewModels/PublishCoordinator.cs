using DeckFlow.Core.Content;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Orchestration;
using DeckFlow.Studio.Services;

namespace DeckFlow.Studio.ViewModels;

/// <summary>
/// Exports approved content to the configured private KB root.
/// </summary>
public sealed class PublishCoordinator
{
    private readonly IPrivateKbRootProvider _privateKbRootProvider;
    private readonly IContentKbOrchestrator _orchestrator;
    private readonly IContentSiteIndexStore _indexStore;
    private readonly ContentKbOrchestratorOptions _options;
    private readonly PublishStateDeriver _deriver;
    private readonly CreatorSuppressionRowFilter _suppressionFilter;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<PublishCoordinator> _logger;

    internal StringComparison PrunePathComparison { get; init; } = PrivateKbRoot.PathComparison;

    internal Action<string> DeleteStaleBody { get; set; } = File.Delete;

    /// <summary>Creates the coordinator with a lazy private-root resolver.</summary>
    public PublishCoordinator(
        IPrivateKbRootProvider privateKbRootProvider,
        IContentKbOrchestrator orchestrator,
        IContentSiteIndexStore indexStore,
        ContentKbOrchestratorOptions options,
        PublishStateDeriver deriver,
        CreatorSuppressionRowFilter suppressionFilter,
        TimeProvider timeProvider,
        ILogger<PublishCoordinator> logger)
    {
        ArgumentNullException.ThrowIfNull(privateKbRootProvider);
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(indexStore);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(deriver);
        ArgumentNullException.ThrowIfNull(suppressionFilter);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);
        _privateKbRootProvider = privateKbRootProvider;
        _orchestrator = orchestrator;
        _indexStore = indexStore;
        _options = options;
        _deriver = deriver;
        _suppressionFilter = suppressionFilter;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <summary>
    /// Reads approved rows, derives the publish-state
    /// summary, and resolves the data root (parent of <c>ArtifactRoot</c>, which already carries the
    /// content-kb/ segment — D-01/D-03/D-10).
    /// </summary>
    public async Task<PublishInitData> LoadInitDataAsync(CancellationToken cancellationToken)
    {
        var rows = await _suppressionFilter.GetAllowedAsync(await _indexStore.GetApprovedRowsAsync(cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
        var summary = rows
            .GroupBy(r => _deriver.Derive(r.PushedToProdUtc, r.IsVisible, r.IndexedUtc))
            .Select(g => (State: g.Key, Count: g.Count()))
            .OrderBy(x => x.State)
            .ToList();
        var dataRoot = Path.GetDirectoryName(_options.ArtifactRoot) ?? _options.ArtifactRoot;
        return new PublishInitData(rows.Count, dataRoot, summary);
    }

    /// <summary>
    /// Copies approved artifacts before replacing the approved-only seed in the private KB root. Returns
    /// a status discriminating seed-export failure and artifact-copy failure from success so the page
    /// can surface the matching operator copy. Throws
    /// <see cref="OperationCanceledException"/> on cancellation before seed replacement; other exceptions propagate to the
    /// page's generic handler.
    /// </summary>
    public async Task<PublishExportResult> ExportToPrivateRootAsync(
        string dataRoot,
        IOrchestratorProgress progress,
        CancellationToken cancellationToken)
    {
        var privateKbRoot = _privateKbRootProvider.GetRoot();
        var seedAbsPath = privateKbRoot.SeedFile;

        // Step 1: Copy approved artifacts from the Studio data root into the private root.
        // CopyArtifactsToRepoAsync containment-guards both ends and throws (publish-blocking)
        // on a missing source (D-01/D-03/D-10).
        IReadOnlyList<string> copiedArtifactPaths;
        IReadOnlyList<ContentIndexExportRow> exportRows;
        try
        {
            exportRows = await _orchestrator.GetApprovedExportRowsAsync(cancellationToken).ConfigureAwait(false);
            copiedArtifactPaths = await _orchestrator.CopyArtifactsToRepoAsync(
                dataRoot, privateKbRoot.Root, exportRows.Select(row => row.ArtifactPath).ToArray(), cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            var artifactPath = exception is ContentArtifactCopyException copyException
                ? copyException.RelativeArtifactPath
                : null;
            _logger.LogError(exception, "Could not copy approved content artifact {ArtifactPath} to the private KB root.", artifactPath);
            return PublishExportResult.ArtifactCopyFailure(artifactPath);
        }

        // Step 2: Write the approved-only LF seed into the private root.
        var exportResult = await _orchestrator.ExportIndexToFileAsync(seedAbsPath, exportRows, progress, cancellationToken).ConfigureAwait(false);
        if (!exportResult.Success)
        {
            return PublishExportResult.SeedExportFailure(exportResult.Message ?? string.Empty);
        }

        var writtenPaths = new List<string> { Path.GetRelativePath(privateKbRoot.Root, privateKbRoot.SeedFile) };
        writtenPaths.AddRange(copiedArtifactPaths);
        var stateRecorded = true;
        try
        {
            await _indexStore.MarkExportedAsync(exportResult.Rows.Select(row => (row.NaturalKeyType, row.NaturalKeyValue)).ToArray(),
                _timeProvider.GetUtcNow(), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException and not StackOverflowException and not AccessViolationException)
        {
            _logger.LogError(exception, "Could not record publish state for exported content.");
            stateRecorded = false;
        }

        var prunedCount = 0;
        var pruneFailed = false;
        if (stateRecorded && !cancellationToken.IsCancellationRequested)
        {
            (prunedCount, pruneFailed) = PruneStaleBodies(privateKbRoot, exportResult.Rows, cancellationToken);
        }
        _logger.LogInformation("Removed {PrunedCount} stale exported content files.", prunedCount);
        return PublishExportResult.SuccessResult(writtenPaths.AsReadOnly()) with
        {
            PublishStateRecorded = stateRecorded,
            PrunedCount = prunedCount,
            PruneFailed = pruneFailed,
        };
    }

    private (int Pruned, bool Failed) PruneStaleBodies(
        PrivateKbRoot root,
        IReadOnlyList<ContentIndexExportRow> rows,
        CancellationToken cancellationToken)
    {
        var prunedCount = 0;
        try
        {
            var contentDir = Path.GetFullPath(root.ContentKbDir);
            if (!Directory.Exists(contentDir) || (File.GetAttributes(contentDir) & FileAttributes.ReparsePoint) != 0)
            {
                return (prunedCount, false);
            }

            var comparer = StringComparer.FromComparison(PrunePathComparison);
            var seedFile = Path.GetFullPath(root.SeedFile);
            var prefix = contentDir + Path.DirectorySeparatorChar;
            var referenced = rows.Select(row => Path.GetFullPath(Path.Combine(root.Root, row.ArtifactPath)))
                .ToHashSet(comparer);
            var candidates = Directory.EnumerateFiles(contentDir, "*.md", new EnumerationOptions
            {
                RecurseSubdirectories = true,
                AttributesToSkip = FileAttributes.ReparsePoint,
                IgnoreInaccessible = false,
            })
                .Select(Path.GetFullPath)
                .Where(path => path.StartsWith(prefix, PrunePathComparison)
                    && !comparer.Equals(path, seedFile)
                    && !referenced.Contains(path))
                .ToArray();

            // The export is already committed; cancellation stops optional cleanup without changing its outcome.
            foreach (var path in candidates)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    return (prunedCount, false);
                }

                DeleteStaleBody(path);
                prunedCount++;
            }

            return (prunedCount, false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException and not StackOverflowException and not AccessViolationException)
        {
            _logger.LogWarning(exception, "Could not finish pruning stale exported content files after removing {PrunedCount} files.", prunedCount);
            return (prunedCount, true);
        }
    }
}

/// <summary>Approved-row summary resolved for the Publish page on load.</summary>
/// <param name="ApprovedCount">Count of approved rows ready to publish.</param>
/// <param name="DataRoot">Studio data root (parent of <c>ArtifactRoot</c>).</param>
/// <param name="StateSummary">Per-publish-state counts across the approved rows, ordered by state.</param>
public sealed record PublishInitData(
    int ApprovedCount,
    string DataRoot,
    IReadOnlyList<(PublishState State, int Count)> StateSummary);

/// <summary>Discriminates the outcome of the Publish export-and-diff stage.</summary>
public enum PublishExportStatus
{
    /// <summary>Seed export and artifact copy completed.</summary>
    Success,

    /// <summary>The orchestrator reported the seed export itself failed.</summary>
    SeedExportFailed,

    /// <summary>An approved artifact was missing or unreadable during the private-root copy.</summary>
    ArtifactCopyFailed,
}

/// <summary>
/// Result of <see cref="PublishCoordinator.ExportToPrivateRootAsync"/>.
/// </summary>
/// <param name="Status">Outcome discriminator.</param>
/// <param name="SeedExportMessage">Seed failure message.</param>
/// <param name="WrittenPaths">Private-root-relative paths written on success.</param>
public sealed record PublishExportResult(
    PublishExportStatus Status,
    string SeedExportMessage,
    IReadOnlyList<string> WrittenPaths)
{
    /// <summary>Relative failed artifact path; null when unknown or not a copy failure.</summary>
    public string? FailedArtifactPath { get; init; }

    /// <summary>Whether the local publish state was recorded after export.</summary>
    public bool PublishStateRecorded { get; init; } = true;

    /// <summary>Number of stale exported body files removed after recording publish state.</summary>
    public int PrunedCount { get; init; }

    /// <summary>Whether optional stale-file cleanup failed after the export committed.</summary>
    public bool PruneFailed { get; init; }

    /// <summary>Builds a seed-export-failure result carrying the orchestrator message.</summary>
    public static PublishExportResult SeedExportFailure(string message) => new(
        PublishExportStatus.SeedExportFailed,
        message,
        Array.Empty<string>());

    /// <summary>Builds an artifact-copy-failure result.</summary>
    public static PublishExportResult ArtifactCopyFailure(string? artifactPath = null) => new(
        PublishExportStatus.ArtifactCopyFailed,
        string.Empty,
        Array.Empty<string>())
    {
        FailedArtifactPath = artifactPath,
    };

    /// <summary>Builds a success result listing every private-root-relative output.</summary>
    public static PublishExportResult SuccessResult(IReadOnlyList<string> writtenPaths) => new(
        PublishExportStatus.Success,
        string.Empty,
        writtenPaths);
}
