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
    /// Copies approved artifacts into the private KB root and records publish state.
    /// Cancellation during the snapshot read or copy throws <see cref="OperationCanceledException"/>.
    /// After the copy, cancellation or failure only affects state recording.
    /// </summary>
    public async Task<PublishExportResult> ExportToPrivateRootAsync(
        string dataRoot,
        CancellationToken cancellationToken)
    {
        var privateKbRoot = _privateKbRootProvider.GetRoot();
        if (PrivateKbRoot.IsSameDirectory(dataRoot, privateKbRoot.Root))
        {
            throw new InvalidOperationException(
                $"{PrivateKbRoot.EnvironmentVariableName} resolves to Studio's data directory: {privateKbRoot.Root}. Point it at a separate folder and restart Studio.");
        }

        // Step 1: Copy approved artifacts from the Studio data root into the private root.
        // CopyApprovedArtifactsToPrivateKbRootAsync containment-guards both ends and throws (publish-blocking)
        // on a missing source (D-01/D-03/D-10).
        IReadOnlyList<string> copiedArtifactPaths;
        IReadOnlyList<ApprovedArtifact> exportRows;
        var skippedUnpublishedPaths = new List<string>();
        try
        {
            exportRows = await _orchestrator.GetApprovedArtifactsAsync(cancellationToken).ConfigureAwait(false);
            (exportRows, skippedUnpublishedPaths) = PartitionUnpublished(privateKbRoot, exportRows);
            if (skippedUnpublishedPaths.Count > 0)
            {
                _logger.LogInformation("Skipped {SkippedUnpublishedCount} unpublished artifacts during export.", skippedUnpublishedPaths.Count);
            }
            copiedArtifactPaths = await _orchestrator.CopyApprovedArtifactsToPrivateKbRootAsync(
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
            return PublishExportResult.ArtifactCopyFailure(artifactPath) with
            {
                SkippedUnpublishedPaths = skippedUnpublishedPaths.ToArray(),
            };
        }

        var stateRecorded = true;
        try
        {
            await _indexStore.MarkExportedAsync(exportRows.Select(row => (row.NaturalKeyType, row.NaturalKeyValue)).ToArray(),
                _timeProvider.GetUtcNow(), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException and not StackOverflowException and not AccessViolationException)
        {
            _logger.LogError(exception, "Could not record publish state for exported content.");
            stateRecorded = false;
        }

        return PublishExportResult.SuccessResult(copiedArtifactPaths) with
        {
            PublishStateRecorded = stateRecorded,
            SkippedUnpublishedPaths = skippedUnpublishedPaths.ToArray(),
        };
    }

    private static (IReadOnlyList<ApprovedArtifact> remaining, List<string> skipped) PartitionUnpublished(
        PrivateKbRoot privateKbRoot, IReadOnlyList<ApprovedArtifact> rows)
    {
        // Why: Skipped rows deliberately stay unexported so an ordinary publish cannot restore unpublished notes.
        var remaining = new List<ApprovedArtifact>();
        var skipped = new List<string>();
        foreach (var row in rows)
        {
            if (PublishedArtifactPaths.TryResolveUnpublished(privateKbRoot, row.ArtifactPath, out var unpublishedFile)
                && File.Exists(unpublishedFile))
                skipped.Add(row.ArtifactPath);
            else
                remaining.Add(row);
        }
        return (remaining, skipped);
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
    /// <summary>Approved artifacts were copied.</summary>
    Success,

    /// <summary>An approved artifact was missing or unreadable during the private-root copy.</summary>
    ArtifactCopyFailed,
}

/// <summary>
/// Result of <see cref="PublishCoordinator.ExportToPrivateRootAsync"/>.
/// </summary>
/// <param name="Status">Outcome discriminator.</param>
/// <param name="WrittenPaths">Private-root-relative paths written on success.</param>
public sealed record PublishExportResult(
    PublishExportStatus Status,
    IReadOnlyList<string> WrittenPaths)
{
    /// <summary>Approved artifact paths skipped because they are unpublished.</summary>
    public IReadOnlyList<string> SkippedUnpublishedPaths { get; init; } = Array.Empty<string>();

    /// <summary>Relative failed artifact path; null when unknown or not a copy failure.</summary>
    public string? FailedArtifactPath { get; init; }

    /// <summary>Whether the local publish state was recorded after export.</summary>
    public bool PublishStateRecorded { get; init; } = true;

    /// <summary>Builds an artifact-copy-failure result.</summary>
    public static PublishExportResult ArtifactCopyFailure(string? artifactPath = null) => new(
        PublishExportStatus.ArtifactCopyFailed,
        Array.Empty<string>())
    {
        FailedArtifactPath = artifactPath,
    };

    /// <summary>Builds a success result listing every private-root-relative output.</summary>
    public static PublishExportResult SuccessResult(IReadOnlyList<string> writtenPaths) => new(
        PublishExportStatus.Success,
        writtenPaths);
}
