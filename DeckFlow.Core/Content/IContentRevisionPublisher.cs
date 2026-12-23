using DeckFlow.Core.Knowledge;

namespace DeckFlow.Core.Content;

/// <summary>
/// Replaces a video's published distill revision.
/// </summary>
public interface IContentRevisionPublisher
{
    /// <summary>Publishes a targeted revision in one transaction on the shared content database.</summary>
    /// <param name="videoId">Identifier of the owning video.</param>
    /// <param name="indexRow">New site-index content fields.</param>
    /// <param name="body">Replacement summary body.</param>
    /// <param name="clips">Timestamped excerpts with their sort order.</param>
    /// <param name="tagsByDimension">Replacement tag values by dimension.</param>
    /// <param name="publishFilesAndCommit">Installs the files, invokes the database commit, and restores the files if either fails.</param>
    /// <param name="reportRollbackFailure">Reports a database rollback or cleanup error.</param>
    /// <param name="cancellationToken">Cancellation token for publication up to the commit decision.</param>
    Task PublishRedistillAsync(
        long videoId,
        ContentSiteIndexRow indexRow,
        string body,
        IReadOnlyList<(int TimestampS, string Excerpt, int SortOrder)> clips,
        IReadOnlyDictionary<string, IReadOnlyList<string>> tagsByDimension,
        Func<Func<Task>, Task> publishFilesAndCommit,
        Action<Exception, string> reportRollbackFailure,
        CancellationToken cancellationToken = default);
}
