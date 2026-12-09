namespace DeckFlow.Core.Orchestration;

/// <summary>
/// Exports published Content KB site-index rows for host-owned JSON serialization and file output.
/// </summary>
public interface IContentIndexExporter
{
    /// <summary>
    /// Exports published site-index rows.
    /// </summary>
    /// <param name="progress">Optional synchronous progress sink.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Structured exported rows and status information.</returns>
    Task<ContentIndexExportResult> ExportIndexAsync(
        IOrchestratorProgress? progress = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Serializes the supplied site-index rows to <paramref name="seedPath"/> with guaranteed
    /// LF line endings (no CRLF) and the same JSON byte-shape as the CLI export (camelCase,
    /// 2-space indent, trailing newline). Parent directories are created when absent.
    /// </summary>
    /// <param name="seedPath">Absolute path to the seed JSON file to write.</param>
    /// <param name="exportRows">The approved-row snapshot to serialize without querying the index.</param>
    /// <param name="progress">Optional synchronous progress sink.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>
    /// <see cref="ContentIndexExportResult.Success"/> is <see langword="true"/> on success and
    /// the <see cref="ContentIndexExportResult.RowCount"/> reflects the approved row count;
    /// <see langword="false"/> with <see cref="ContentIndexExportResult.Message"/> on I/O failure.
    /// </returns>
    Task<ContentIndexExportResult> ExportIndexToFileAsync(
        string seedPath,
        IReadOnlyList<ContentIndexExportRow> exportRows,
        IOrchestratorProgress? progress = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Fetches the approved, suppression-filtered rows as one export snapshot.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The approved rows to use for artifact copying and seed output.</returns>
    Task<IReadOnlyList<ContentIndexExportRow>> GetApprovedExportRowsAsync(
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Materializes an EXPLICIT set of markdown artifacts (by repo-relative <c>ArtifactPath</c>)
    /// from the Studio data root into the repo working tree, applying containment guards to both
    /// source and destination. The caller supplies the exact paths from its export snapshot.
    /// </summary>
    /// <param name="dataRoot">The Studio data directory — the PARENT of <c>ArtifactRoot</c>.</param>
    /// <param name="repoRoot">Absolute path to the git working tree root.</param>
    /// <param name="artifactPaths">Repo-relative artifact paths to copy (each begins with <c>content-kb/</c>).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The list of repo-relative artifact paths that were copied, for use as commit pathspecs.</returns>
    /// <exception cref="InvalidOperationException">Thrown when a source artifact file is missing.</exception>
    /// <exception cref="ArgumentException">Thrown when a path is rooted, traversing, or pathspec-magic.</exception>
    Task<IReadOnlyList<string>> CopyArtifactsToRepoAsync(
        string dataRoot,
        string repoRoot,
        IReadOnlyList<string> artifactPaths,
        CancellationToken cancellationToken = default);
}
