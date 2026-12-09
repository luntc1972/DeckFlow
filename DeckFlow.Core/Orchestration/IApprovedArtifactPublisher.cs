namespace DeckFlow.Core.Orchestration;

/// <summary>
/// Reads approved artifacts and copies them into the private KB root.
/// </summary>
public interface IApprovedArtifactPublisher
{
    /// <summary>
    /// Fetches approved, suppression-filtered artifact paths and natural keys as one snapshot.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The approved rows used for artifact copying and publish-state stamping.</returns>
    Task<IReadOnlyList<ApprovedArtifact>> GetApprovedArtifactsAsync(
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Copies an explicit set of approved markdown artifacts from the Studio data root into the
    /// private KB root, applying containment guards to both source and destination.
    /// The caller supplies the exact relative paths from its approved-artifact snapshot.
    /// </summary>
    /// <param name="dataRoot">The Studio data directory — the PARENT of <c>ArtifactRoot</c>.</param>
    /// <param name="targetRoot">Absolute path to the private KB root.</param>
    /// <param name="artifactPaths">Root-relative artifact paths to copy (each begins with <c>content-kb/</c>).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The list of root-relative artifact paths that were copied.</returns>
    /// <exception cref="ContentArtifactCopyException">Thrown when an artifact path is invalid or an artifact cannot be copied.</exception>
    /// <exception cref="ArgumentException">Thrown when a root is null or whitespace, or both roots resolve to the same directory.</exception>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="artifactPaths"/> is null.</exception>
    Task<IReadOnlyList<string>> CopyApprovedArtifactsToPrivateKbRootAsync(
        string dataRoot,
        string targetRoot,
        IReadOnlyList<string> artifactPaths,
        CancellationToken cancellationToken = default);
}
