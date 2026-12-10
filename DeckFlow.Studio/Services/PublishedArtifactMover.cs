using DeckFlow.Core.Content;
using DeckFlow.Core.Knowledge;

namespace DeckFlow.Studio.Services;

/// <summary>Moves notes and their optional prompt between published and unpublished storage.</summary>
/// <param name="rootProvider">Provider for the private KB root.</param>
/// <param name="logger">Logger for move outcomes.</param>
public sealed class PublishedArtifactMover(IPrivateKbRootProvider rootProvider, ILogger<PublishedArtifactMover> logger)
{
    /// <summary>Withdraws an artifact while retaining its files.</summary>
    /// <param name="relativePath">Published notes path relative to the KB root.</param>
    /// <param name="cancellationToken">Token checked before any files are moved.</param>
    public Task<PublishedArtifactMoveResult> UnpublishAsync(string relativePath, CancellationToken cancellationToken = default) =>
        MoveAsync(relativePath, PublishedArea.Published, cancellationToken);

    /// <summary>Restores a previously withdrawn artifact.</summary>
    /// <param name="relativePath">Unpublished notes path relative to the KB root.</param>
    /// <param name="cancellationToken">Token checked before any files are moved.</param>
    public Task<PublishedArtifactMoveResult> RestoreAsync(string relativePath, CancellationToken cancellationToken = default) =>
        MoveAsync(relativePath, PublishedArea.Unpublished, cancellationToken);

    private Task<PublishedArtifactMoveResult> MoveAsync(string relativePath, PublishedArea from, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var root = rootProvider.GetRoot();
            if (!PublishedArtifactPaths.TryResolve(root, relativePath, false, out var source)
                || !relativePath.StartsWith(PublishedArtifactPaths.AreaName(from) + "/", StringComparison.Ordinal)
                || !PublishedArtifactPaths.IsNotesArtifact(relativePath))
                return Failure(relativePath, "The artifact path is unsafe or belongs to the wrong area.");
            if (!File.Exists(source)) return Failure(relativePath, "The source notes file is missing.");
            var sourceName = Path.GetFileName(source);
            if (!new DirectoryInfo(Path.GetDirectoryName(source)!).EnumerateFiles()
                .Any(file => string.Equals(file.Name, sourceName, StringComparison.Ordinal)))
                return Failure(relativePath, "The artifact path does not match the file on disk.");

            var to = from == PublishedArea.Published ? PublishedArea.Unpublished : PublishedArea.Published;
            if (!PublishedArtifactPaths.TryMapArea(root, relativePath, from, to, out var destinationPath, out var destination))
                return Failure(relativePath, "The notes or prompt path is unsafe or contains a link.");
            var sourcePromptPath = ContentKbPromptResolver.PromptPathFor(relativePath)!;
            var destinationPromptPath = ContentKbPromptResolver.PromptPathFor(destinationPath)!;
            if (!PublishedArtifactPaths.TryResolve(root, sourcePromptPath, false, out var sourcePrompt)
                || !PublishedArtifactPaths.TryResolve(root, destinationPromptPath, false, out var destinationPrompt))
                return Failure(relativePath, "The notes or prompt path is unsafe or contains a link.");
            if (File.Exists(destination) || Directory.Exists(destination)
                || File.Exists(destinationPrompt) || Directory.Exists(destinationPrompt))
                return Failure(relativePath, "The destination notes or prompt already exists. Nothing was moved.");

            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            // Recheck both paths after creating the destination directory.
            if (!PublishedArtifactPaths.TryResolve(root, destinationPath, requireFile: false, out destination)
                || !PublishedArtifactPaths.TryResolve(root, destinationPromptPath, requireFile: false, out destinationPrompt))
                return Failure(relativePath, "The destination path contains a link.");
            File.Move(source, destination);
            try
            {
                if (File.Exists(sourcePrompt)) File.Move(sourcePrompt, destinationPrompt);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                try { File.Move(destination, source); }
                catch (Exception rollback) when (rollback is IOException or UnauthorizedAccessException)
                {
                    logger.LogError(rollback, "Rollback failed for artifact {RelativePath}", relativePath);
                    return Failure(relativePath, "The prompt move and notes rollback failed. Notes remain in the destination; prompt remains in the source.");
                }
                logger.LogWarning(ex, "Prompt move failed for artifact {RelativePath}; notes restored", relativePath);
                return Failure(relativePath, "The prompt could not be moved. The notes were restored; try again.");
            }

            try { Directory.Delete(Path.GetDirectoryName(source)!, recursive: false); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            logger.LogInformation("Moved artifact {RelativePath} to {DestinationPath}", relativePath, destinationPath);
            return Task.FromResult(new PublishedArtifactMoveResult(true, "Artifact moved successfully."));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            logger.LogWarning(ex, "Artifact move failed for {RelativePath}", relativePath);
            return Failure(relativePath, "Unable to move the artifact. Check folder permissions and try again.");
        }
    }

    private Task<PublishedArtifactMoveResult> Failure(string relativePath, string message)
    {
        logger.LogWarning("Artifact move refused for {RelativePath}: {Reason}", relativePath, message);
        return Task.FromResult(new PublishedArtifactMoveResult(false, message));
    }
}
