using System.Data.Common;
using Dapper;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Storage;

namespace DeckFlow.Core.Content;

/// <summary>
/// Publishes a distill revision across the content tables and artifact files.
/// </summary>
public sealed class ContentRevisionPublisher : IContentRevisionPublisher
{
    private readonly RelationalDatabaseConnection _connectionInfo;
    private readonly ContentVideoStore _videoStore;
    private readonly ContentSiteIndexStore _indexStore;
    private readonly Func<CancellationToken, Task<DbConnection>>? _connectionFactoryOverride;

    /// <summary>
    /// Creates a publisher that shares the stores' schema initialization.
    /// </summary>
    /// <param name="videoStore">Video store for the publication database.</param>
    /// <param name="indexStore">Site-index store for the same database.</param>
    public ContentRevisionPublisher(ContentVideoStore videoStore, ContentSiteIndexStore indexStore)
        : this(videoStore, indexStore, connectionFactoryOverride: null)
    {
    }

    // Why: SQLite fault-injection tests register functions on the publication connection.
    internal ContentRevisionPublisher(
        ContentVideoStore videoStore,
        ContentSiteIndexStore indexStore,
        Func<CancellationToken, Task<DbConnection>>? connectionFactoryOverride)
    {
        ArgumentNullException.ThrowIfNull(videoStore);
        ArgumentNullException.ThrowIfNull(indexStore);
        if (videoStore.ConnectionInfo != indexStore.ConnectionInfo)
        {
            throw new ArgumentException("The video and site-index stores must share a database.", nameof(indexStore));
        }

        _connectionInfo = videoStore.ConnectionInfo;
        _videoStore = videoStore;
        _indexStore = indexStore;
        _connectionFactoryOverride = connectionFactoryOverride;
    }

    /// <inheritdoc />
    public async Task PublishRedistillAsync(
        long videoId,
        ContentSiteIndexRow indexRow,
        string body,
        IReadOnlyList<(int TimestampS, string Excerpt, int SortOrder)> clips,
        IReadOnlyDictionary<string, IReadOnlyList<string>> tagsByDimension,
        Func<Func<Task>, Task> publishFilesAndCommit,
        Action<Exception, string> reportRollbackFailure,
        CancellationToken cancellationToken = default)
    {
        await _indexStore.EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);
        ArgumentException.ThrowIfNullOrWhiteSpace(body);
        ArgumentNullException.ThrowIfNull(clips);
        ArgumentNullException.ThrowIfNull(tagsByDimension);
        await _videoStore.EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);

        Exception? publicationFailure = null;
        var committed = false;
        try
        {
            await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await connection.ExecuteAsync(ContentSiteIndexStore.CreateContentUpsertCommand(
                    indexRow, transaction, cancellationToken)).ConfigureAwait(false);
                await ReplaceDistillOutputAsync(connection, transaction, videoId, body, clips, tagsByDimension, cancellationToken).ConfigureAwait(false);
                await connection.ExecuteAsync(ContentVideoStore.CreateDistillStatusCommand(
                    _connectionInfo.IsPostgres, videoId,
                    DistillationValidation.DistillStatusDistilled, null, transaction, cancellationToken)).ConfigureAwait(false);

                // Why: Keep the database write lock until the files are installed or restored.
                await publishFilesAndCommit(async () =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    // Why: Once the commit decision is made, get the database result even if the caller cancels.
                    await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
                    committed = true;
                }).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                publicationFailure = exception;
                try
                {
                    // Why: The request may already be cancelled when the database needs to roll back.
                    await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception rollbackFailure)
                {
                    reportRollbackFailure(rollbackFailure, "roll back database transaction");
                }

                throw;
            }
        }
        catch (Exception cleanupFailure) when (committed ||
            (publicationFailure is not null && !ReferenceEquals(cleanupFailure, publicationFailure)))
        {
            // Why: Transaction or connection disposal must preserve the original publication result.
            reportRollbackFailure(cleanupFailure, "dispose database transaction or connection");
            if (publicationFailure is not null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(publicationFailure);
            }
        }
    }

    private static async Task ReplaceDistillOutputAsync(
        DbConnection connection,
        DbTransaction transaction,
        long videoId,
        string body,
        IReadOnlyList<(int TimestampS, string Excerpt, int SortOrder)> clips,
        IReadOnlyDictionary<string, IReadOnlyList<string>> tagsByDimension,
        CancellationToken cancellationToken = default)
    {
        await connection.ExecuteAsync(new CommandDefinition(
            ContentVideoStore.ClearDistillOutputSql, new { videoId }, transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
        await connection.ExecuteScalarAsync<long>(new CommandDefinition(
            ContentVideoStore.InsertSummarySql, new { videoId, body }, transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);

        foreach (var (timestampS, excerpt, sortOrder) in clips)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(excerpt);
            await connection.ExecuteScalarAsync<long>(new CommandDefinition(
                ContentVideoStore.InsertClipSql, new { videoId, timestampS, excerpt, sortOrder }, transaction,
                cancellationToken: cancellationToken)).ConfigureAwait(false);
        }

        foreach (var (dimension, tags) in tagsByDimension)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(dimension);
            foreach (var tagValue in tags)
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(tagValue);
                await connection.ExecuteScalarAsync<long>(new CommandDefinition(
                    ContentVideoStore.InsertTagSql, new { videoId, dimension, tagValue }, transaction,
                    cancellationToken: cancellationToken)).ConfigureAwait(false);
            }
        }
    }

    private Task<DbConnection> OpenConnectionAsync(CancellationToken cancellationToken)
        => _connectionFactoryOverride is null
            ? _connectionInfo.OpenConnectionAsync(cancellationToken)
            : _connectionFactoryOverride(cancellationToken);
}
