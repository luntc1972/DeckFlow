using System.Data.Common;
using System.Globalization;
using Dapper;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Storage;

namespace DeckFlow.Core.Content;

/// <summary>
/// Default implementation of <see cref="IContentVideoStore"/> backed by the local Content KB database.
/// </summary>
public sealed class ContentVideoStore : IContentVideoStore
{
    private readonly RelationalDatabaseConnection _connectionInfo;
    private readonly ICreatorSuppressionStore? _suppressionStore;
    private readonly Func<CancellationToken, Task<DbConnection>>? _connectionFactoryOverride;
    private readonly SemaphoreSlim _schemaGate = new(1, 1);
    private volatile bool _schemaReady;

    /// <summary>
    /// Creates a SQLite-backed store using the file at <paramref name="databasePath"/>.
    /// </summary>
    /// <param name="databasePath">Path to the SQLite file.</param>
    /// <param name="suppressionStore">Creator suppression dependency.</param>
    public ContentVideoStore(string databasePath, ICreatorSuppressionStore? suppressionStore = null)
        : this(RelationalDatabaseConnection.FromSqlitePath(databasePath), suppressionStore) { }

    /// <summary>
    /// Creates a store using the supplied <see cref="RelationalDatabaseConnection"/>.
    /// </summary>
    /// <param name="connectionInfo">Provider + connection string descriptor.</param>
    /// <param name="suppressionStore">Creator suppression dependency.</param>
    public ContentVideoStore(RelationalDatabaseConnection connectionInfo, ICreatorSuppressionStore? suppressionStore = null)
        : this(connectionInfo, suppressionStore, connectionFactoryOverride: null) { }

    // Why: SQLite publication tests install connection-local functions that inject faults at SQL statements.
    internal ContentVideoStore(
        RelationalDatabaseConnection connectionInfo,
        ICreatorSuppressionStore? suppressionStore,
        Func<CancellationToken, Task<DbConnection>>? connectionFactoryOverride)
    {
        ArgumentNullException.ThrowIfNull(connectionInfo);
        _connectionInfo = connectionInfo;
        _suppressionStore = suppressionStore;
        _connectionFactoryOverride = connectionFactoryOverride;
        if (_connectionInfo.IsSqlite)
        {
            var directory = Path.GetDirectoryName(_connectionInfo.ExtractSqlitePath());
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }
        }
    }

    /// <inheritdoc />
    public async Task EnsureSchemaAsync(CancellationToken cancellationToken = default)
    {
        if (_schemaReady) return;
        await _schemaGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_schemaReady) return;

            // Why: REVIEW #1 / D-04 require content_sources to exist before content_videos
            // declares its FK parent, and Postgres rejects FKs to missing parent tables.
            var sourceStore = new ContentSourceStore(_connectionInfo, _suppressionStore);
            await sourceStore.EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);

            await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            // Why: schema creation is an intentional raw ADO.NET carve-out for this phase.
            await using var create = connection.CreateCommand();
            create.CommandText = _connectionInfo.IsPostgres ? PostgresCreateTableSql : SqliteCreateTableSql;
            await create.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            await EnsureDistillStatusSchemaAsync(connection, cancellationToken).ConfigureAwait(false);

            _schemaReady = true;
        }
        finally
        {
            _schemaGate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<long> InsertVideoAsync(
        long sourceId,
        string? youtubeVideoId,
        string? rssGuid,
        string title,
        string videoUrl,
        DateTimeOffset? publishedUtc,
        string transcriptStatus,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentException.ThrowIfNullOrWhiteSpace(videoUrl);
        ArgumentException.ThrowIfNullOrWhiteSpace(transcriptStatus);
        var hasYoutubeVideoId = !string.IsNullOrWhiteSpace(youtubeVideoId);
        var hasRssGuid = !string.IsNullOrWhiteSpace(rssGuid);
        if (hasYoutubeVideoId == hasRssGuid)
        {
            throw new ArgumentException(
                "Exactly one of youtubeVideoId or rssGuid must be supplied for a content video.",
                nameof(youtubeVideoId));
        }

        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await connection.ExecuteScalarAsync<long>(new CommandDefinition(
            InsertVideoSql,
            new { sourceId, youtubeVideoId, rssGuid, title, videoUrl, publishedUtc, transcriptStatus },
            cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<ContentVideo?> GetVideoByYoutubeIdAsync(
        long sourceId,
        string youtubeVideoId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(youtubeVideoId);
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await connection.QuerySingleOrDefaultAsync<ContentVideo>(new CommandDefinition(
            GetVideoByYoutubeIdSql,
            new { sourceId, youtubeVideoId },
            cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<LegacyBracketTaggedItem>> ListLegacyBracketTaggedItemsAsync(
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await CheckRetagSchemaAsync(connection, cancellationToken).ConfigureAwait(false);
        var rows = await connection.QueryAsync<(string KeyType, string Key, string TagValue, string? Transcript)>(new CommandDefinition(
            ListLegacyBracketTaggedItemsSql,
            new
            {
                bracket = ContentTagDimension.Bracket,
                youtube = ContentSourceType.Youtube,
                podcast = ContentSourceType.Podcast,
                core = "Core",
                upgraded = "Upgraded",
                optimized = "Optimized",
                cedh = ContentTagVocabulary.Cedh,
                unlimited = "Unlimited"
            },
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        return rows.GroupBy(row => (row.KeyType, row.Key))
            .OrderBy(group => group.Key.KeyType, StringComparer.Ordinal)
            .ThenBy(group => group.Key.Key, StringComparer.Ordinal)
            .Select(group => new LegacyBracketTaggedItem(
                group.Key.KeyType,
                group.Key.Key,
                group.Select(row => row.TagValue).OrderBy(tag => tag, StringComparer.Ordinal).ToArray(),
                group.First().Transcript))
            .ToArray();
    }

    private async Task CheckRetagSchemaAsync(DbConnection connection, CancellationToken cancellationToken)
    {
        var sql = _connectionInfo.IsSqlite
            ? "SELECT name FROM sqlite_master WHERE type = 'table' AND name IN @tables"
            : """
              SELECT table_name FROM information_schema.tables
               WHERE table_schema = ANY(current_schemas(false))
                 AND table_type = 'BASE TABLE' AND table_name = ANY(@tables)
              """;
        string[] tables = ["content_videos", "content_tags", "content_transcripts"];
        var existing = await connection.QueryAsync<string>(
            new CommandDefinition(sql, new { tables }, cancellationToken: cancellationToken)).ConfigureAwait(false);
        var missing = tables.Except(existing, StringComparer.Ordinal).ToArray();
        if (missing.Length > 0)
        {
            throw new MissingContentSchemaException(missing);
        }
    }

    /// <inheritdoc />
    public async Task<ContentVideo?> GetVideoByNaturalKeyAsync(
        string keyType,
        string key,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var parameters = keyType switch
        {
            ContentSourceType.Youtube => new { youtubeVideoId = (string?)key, rssGuid = (string?)null },
            ContentSourceType.Podcast => new { youtubeVideoId = (string?)null, rssGuid = (string?)key },
            _ => throw new ArgumentOutOfRangeException(nameof(keyType), keyType, "Unknown content natural-key type.")
        };
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await connection.QuerySingleOrDefaultAsync<ContentVideo>(new CommandDefinition(
            GetVideoByNaturalKeySql,
            parameters,
            cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ContentVideo>> ListVideosPendingDistillAsync(
        long sourceId,
        CancellationToken cancellationToken = default)
    {
        var rows = await QueryPendingDistillRowsAsync(sourceId, cancellationToken).ConfigureAwait(false);
        return rows.Select(row => row.ToContentVideo()).ToList();
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<PendingDistillProjection>> ListPendingDistillDisplayAsync(
        long sourceId,
        CancellationToken cancellationToken = default)
    {
        var rows = await QueryPendingDistillRowsAsync(sourceId, cancellationToken).ConfigureAwait(false);
        return rows.Select(row => row.ToPendingDistillProjection()).ToList();
    }

    /// <inheritdoc />
    public async Task UpdateTranscriptStatusAsync(
        long videoId,
        string status,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(status);
        if (!IsValidTranscriptStatus(status))
        {
            throw new ArgumentException($"Unknown transcript status: {status}.", nameof(status));
        }

        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await connection.ExecuteAsync(new CommandDefinition(
            UpdateTranscriptStatusSql,
            new { videoId, status },
            cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<long> InsertTranscriptAsync(
        long videoId,
        string source,
        string body,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(body);
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await connection.ExecuteScalarAsync<long>(new CommandDefinition(
            InsertTranscriptSql,
            new { videoId, source, body },
            cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<ContentTranscriptBody?> GetLatestTranscriptAsync(
        long videoId,
        CancellationToken cancellationToken = default)
    {
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await connection.QuerySingleOrDefaultAsync<ContentTranscriptBody>(new CommandDefinition(
            GetLatestTranscriptSql,
            new { videoId },
            cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<long> InsertSummaryAsync(long videoId, string body, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(body);
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await connection.ExecuteScalarAsync<long>(new CommandDefinition(
            InsertSummarySql,
            new { videoId, body },
            cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<long> InsertClipAsync(
        long videoId,
        int timestampS,
        string excerpt,
        int sortOrder,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(excerpt);
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await connection.ExecuteScalarAsync<long>(new CommandDefinition(
            InsertClipSql,
            new { videoId, timestampS, excerpt, sortOrder },
            cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<long> InsertTagAsync(
        long videoId,
        string dimension,
        string tagValue,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dimension);
        ArgumentException.ThrowIfNullOrWhiteSpace(tagValue);
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await connection.ExecuteScalarAsync<long>(new CommandDefinition(
            InsertTagSql,
            new { videoId, dimension, tagValue },
            cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task DeleteVideoAsync(long videoId, CancellationToken cancellationToken = default)
    {
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await connection.ExecuteAsync(new CommandDefinition(
            """
            DELETE FROM content_videos
             WHERE id = @videoId;
            """,
            new { videoId },
            cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<int> DeleteVideoByYoutubeIdAsync(string youtubeVideoId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(youtubeVideoId);

        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await connection.ExecuteAsync(new CommandDefinition(
            """
            DELETE FROM content_videos
             WHERE youtube_video_id = @youtubeVideoId;
            """,
            new { youtubeVideoId },
            cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<int> DeleteAllVideosAsync(CancellationToken cancellationToken = default)
    {
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await connection.ExecuteAsync(new CommandDefinition(
            """
            DELETE FROM content_videos;
            """,
            cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task ClearDistillOutputAsync(long videoId, CancellationToken cancellationToken = default)
    {
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        // Why: enables idempotent clean re-distill before re-inserting generated
        // child rows, avoiding duplicates and content_tags UNIQUE violations.
        await connection.ExecuteAsync(new CommandDefinition(
            ClearDistillOutputSql,
            new { videoId },
            cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task ReplaceDistillOutputAsync(
        long videoId,
        string body,
        IReadOnlyList<(int TimestampS, string Excerpt, int SortOrder)> clips,
        IReadOnlyDictionary<string, IReadOnlyList<string>> tagsByDimension,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(body);
        ArgumentNullException.ThrowIfNull(clips);
        ArgumentNullException.ThrowIfNull(tagsByDimension);
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await ReplaceDistillOutputAsync(connection, transaction, videoId, body, clips, tagsByDimension, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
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
        ArgumentException.ThrowIfNullOrWhiteSpace(body);
        ArgumentNullException.ThrowIfNull(clips);
        ArgumentNullException.ThrowIfNull(tagsByDimension);
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);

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
                await connection.ExecuteAsync(CreateDistillStatusCommand(videoId,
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
        CancellationToken cancellationToken)
    {
        await connection.ExecuteAsync(new CommandDefinition(
            ClearDistillOutputSql, new { videoId }, transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
        await connection.ExecuteScalarAsync<long>(new CommandDefinition(
            InsertSummarySql, new { videoId, body }, transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);

        foreach (var (timestampS, excerpt, sortOrder) in clips)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(excerpt);
            await connection.ExecuteScalarAsync<long>(new CommandDefinition(
                InsertClipSql, new { videoId, timestampS, excerpt, sortOrder }, transaction,
                cancellationToken: cancellationToken)).ConfigureAwait(false);
        }

        foreach (var (dimension, tags) in tagsByDimension)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(dimension);
            foreach (var tagValue in tags)
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(tagValue);
                await connection.ExecuteScalarAsync<long>(new CommandDefinition(
                    InsertTagSql, new { videoId, dimension, tagValue }, transaction,
                    cancellationToken: cancellationToken)).ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc />
    public async Task<string?> GetDistillStatusAsync(long videoId, CancellationToken cancellationToken = default)
    {
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await connection.QuerySingleOrDefaultAsync<string>(new CommandDefinition(
            GetDistillStatusSql,
            new { videoId },
            cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task SetDistillStatusAsync(
        long videoId,
        string status,
        CancellationToken cancellationToken = default)
        => SetDistillStatusAsync(videoId, status, null, cancellationToken);

    /// <inheritdoc />
    public async Task SetDistillStatusAsync(
        long videoId,
        string status,
        string? reason,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(status);
        if (!IsValidDistillStatus(status))
        {
            throw new ArgumentException($"Unknown distill status: {status}.", nameof(status));
        }

        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await connection.ExecuteAsync(CreateDistillStatusCommand(
            videoId, status, reason, transaction: null, cancellationToken)).ConfigureAwait(false);
    }

    private CommandDefinition CreateDistillStatusCommand(
        long videoId, string status, string? reason, DbTransaction? transaction, CancellationToken cancellationToken)
        => new(
            _connectionInfo.IsPostgres ? PostgresSetDistillStatusSql : SqliteSetDistillStatusSql,
            new { videoId, status, reason = DistillationValidation.NormalizeReason(reason), updatedUtc = DateTimeOffset.UtcNow },
            transaction,
            cancellationToken: cancellationToken);

    /// <inheritdoc />
    public async Task<int> CountTranscriptsByVideoAsync(long videoId, CancellationToken cancellationToken = default)
        => await CountByVideoAsync(CountTranscriptsByVideoSql, videoId, cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public async Task<int> CountSummariesByVideoAsync(long videoId, CancellationToken cancellationToken = default)
        => await CountByVideoAsync(CountSummariesByVideoSql, videoId, cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public async Task<int> CountClipsByVideoAsync(long videoId, CancellationToken cancellationToken = default)
        => await CountByVideoAsync(CountClipsByVideoSql, videoId, cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public async Task<int> CountTagsByVideoAsync(long videoId, CancellationToken cancellationToken = default)
        => await CountByVideoAsync(CountTagsByVideoSql, videoId, cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public async Task<int> DeleteByCreatorAsync(CreatorIdentity identity, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(identity);
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);
        var sourceIds = identity.SourceIds.ToArray();
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var selectSql = _connectionInfo.IsPostgres
            ? "SELECT id FROM content_videos WHERE source_id = ANY(@sourceIds);"
            : "SELECT id FROM content_videos WHERE source_id IN @sourceIds;";
        var videoIds = (await connection.QueryAsync<long>(new CommandDefinition(selectSql, new { sourceIds }, transaction: transaction, cancellationToken: cancellationToken)).ConfigureAwait(false)).ToArray();
        var clipCount = videoIds.Length == 0 ? 0 : await connection.ExecuteAsync(new CommandDefinition(
            _connectionInfo.IsPostgres
                ? "DELETE FROM content_clips WHERE video_id = ANY(@videoIds);"
                : "DELETE FROM content_clips WHERE video_id IN @videoIds;",
            new { videoIds }, transaction: transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
        var deleteSql = _connectionInfo.IsPostgres
            ? "DELETE FROM content_videos WHERE source_id = ANY(@sourceIds);"
            : "DELETE FROM content_videos WHERE source_id IN @sourceIds;";
        var videoCount = await connection.ExecuteAsync(new CommandDefinition(deleteSql, new { sourceIds }, transaction: transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return clipCount + videoCount;
    }

    private Task<DbConnection> OpenConnectionAsync(CancellationToken cancellationToken)
        => _connectionFactoryOverride is null
            ? _connectionInfo.OpenConnectionAsync(cancellationToken)
            : _connectionFactoryOverride(cancellationToken);

    private static bool IsValidTranscriptStatus(string status)
        => status is TranscriptStatus.Pending
            or TranscriptStatus.Captions
            or TranscriptStatus.Whisper
            or TranscriptStatus.Failed
            or TranscriptStatus.SkippedOverCap
            or TranscriptStatus.SkippedNoCaptions;

    private static bool IsValidDistillStatus(string status)
        => status is DistillStatusDistilled
            or DistillStatusSkippedOverCap
            or DistillStatusFailed
            or DistillStatusFiltered;

    private async Task<int> CountByVideoAsync(
        string commandText,
        long videoId,
        CancellationToken cancellationToken)
    {
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await connection.ExecuteScalarAsync<int>(new CommandDefinition(
            commandText,
            new { videoId },
            cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    private async Task EnsureDistillStatusSchemaAsync(
        DbConnection connection,
        CancellationToken cancellationToken)
    {
        // Why: filtered-status schema migration is an intentional raw ADO.NET carve-out for this phase.
        if (_connectionInfo.IsSqlite)
        {
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "SELECT COUNT(*) FROM pragma_table_info('content_distill_status') WHERE name = 'reason';";
            var hasReason = Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture) != 0;
            if (!hasReason)
            {
                command.CommandText = "ALTER TABLE content_distill_status ADD COLUMN reason TEXT;";
                await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            // Why: Preserve existing statuses and timestamps when widening the legacy SQLite constraint.
            if (!await SqliteDistillStatusAllowsFilteredAsync(connection, transaction, cancellationToken).ConfigureAwait(false))
            {
                command.CommandText = """
                    CREATE TABLE content_distill_status_new (
                      video_id    INTEGER PRIMARY KEY REFERENCES content_videos(id) ON DELETE CASCADE,
                      status      TEXT NOT NULL CHECK (status IN ('distilled','skipped_over_cap','failed','filtered')),
                      updated_utc TEXT NOT NULL DEFAULT (datetime('now')),
                      reason      TEXT
                    );
                    INSERT INTO content_distill_status_new (video_id, status, updated_utc, reason)
                    SELECT video_id, status, updated_utc, reason FROM content_distill_status;
                    DROP TABLE content_distill_status;
                    ALTER TABLE content_distill_status_new RENAME TO content_distill_status;
                    """;
                await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return;
        }

        await using var addReason = connection.CreateCommand();
        addReason.CommandText = "ALTER TABLE content_distill_status ADD COLUMN IF NOT EXISTS reason TEXT;";
        await addReason.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

        var constraintName = await GetPostgresDistillStatusConstraintNameAsync(connection, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(constraintName))
        {
            return;
        }

        var definition = await GetPostgresConstraintDefinitionAsync(connection, constraintName, cancellationToken).ConfigureAwait(false);
        if (definition.Contains("'filtered'", StringComparison.Ordinal))
        {
            return;
        }

        await using var alter = connection.CreateCommand();
        alter.CommandText = $"""
            ALTER TABLE content_distill_status
            DROP CONSTRAINT "{constraintName}";
            ALTER TABLE content_distill_status
            ADD CONSTRAINT "{constraintName}"
            CHECK (status IN ('distilled','skipped_over_cap','failed','filtered'));
            """;
        await alter.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<bool> SqliteDistillStatusAllowsFilteredAsync(
        DbConnection connection,
        DbTransaction transaction,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT sql
              FROM sqlite_master
             WHERE type = 'table'
               AND name = 'content_distill_status';
            """;
        var sql = Convert.ToString(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture);
        return sql?.Contains("'filtered'", StringComparison.Ordinal) == true;
    }

    private static async Task<string?> GetPostgresDistillStatusConstraintNameAsync(
        DbConnection connection,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT con.conname
              FROM pg_constraint con
              INNER JOIN pg_class rel ON rel.oid = con.conrelid
              INNER JOIN pg_namespace nsp ON nsp.oid = rel.relnamespace
             WHERE rel.relname = 'content_distill_status'
               AND con.contype = 'c'
               AND pg_get_constraintdef(con.oid) LIKE '%distilled%';
            """;
        var name = Convert.ToString(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture);
        return string.IsNullOrWhiteSpace(name) ? null : name;
    }

    private static async Task<string> GetPostgresConstraintDefinitionAsync(
        DbConnection connection,
        string constraintName,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT pg_get_constraintdef(con.oid)
              FROM pg_constraint con
              INNER JOIN pg_class rel ON rel.oid = con.conrelid
              INNER JOIN pg_namespace nsp ON nsp.oid = rel.relnamespace
             WHERE rel.relname = 'content_distill_status'
               AND con.conname = @constraintName;
            """;
        RelationalDatabaseConnection.AddParameter(command, "@constraintName", constraintName);
        return Convert.ToString(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture) ?? string.Empty;
    }

    private const string GetVideoByYoutubeIdSql = """
        SELECT id,
               source_id,
               youtube_video_id,
               rss_guid,
               title,
               video_url,
               published_utc,
               transcript_status,
               created_utc
          FROM content_videos
         WHERE source_id = @sourceId
           AND youtube_video_id = @youtubeVideoId;
        """;

    private const string ListLegacyBracketTaggedItemsSql = """
        WITH bracket_tags AS (
            SELECT video_id, tag_value, LOWER(tag_value) AS normalized_tag
              FROM content_tags
             WHERE dimension = @bracket
        ), legacy_items AS (
            SELECT video_id
              FROM bracket_tags
             GROUP BY video_id
            HAVING MAX(CASE WHEN normalized_tag IN (LOWER(@core), LOWER(@upgraded), LOWER(@optimized)) THEN 1 ELSE 0 END) = 1
                OR (MAX(CASE WHEN normalized_tag = LOWER(@cedh) THEN 1 ELSE 0 END) = 1
                    AND MAX(CASE WHEN normalized_tag = LOWER(@unlimited) THEN 1 ELSE 0 END) = 0)
        )
        SELECT CASE WHEN v.youtube_video_id IS NOT NULL THEN @youtube ELSE @podcast END,
               COALESCE(v.youtube_video_id, v.rss_guid),
               t.tag_value,
               (SELECT body FROM content_transcripts WHERE video_id = v.id ORDER BY id DESC LIMIT 1)
          FROM legacy_items l
          JOIN content_videos v ON v.id = l.video_id
          JOIN bracket_tags t ON t.video_id = l.video_id;
        """;

    private const string GetVideoByNaturalKeySql = """
        SELECT id,
               source_id,
               youtube_video_id,
               rss_guid,
               title,
               video_url,
               published_utc,
               transcript_status,
               created_utc
          FROM content_videos
         WHERE youtube_video_id = @youtubeVideoId OR rss_guid = @rssGuid;
        """;

    private const string ListVideosPendingDistillSql = """
        SELECT v.id,
               v.source_id,
               v.youtube_video_id,
               v.rss_guid,
               v.title,
               v.video_url,
               v.published_utc,
               v.transcript_status,
               v.created_utc,
               ds.status AS distill_status,
               ds.reason AS distill_reason
          FROM content_videos v
          LEFT JOIN content_distill_status ds
            ON ds.video_id = v.id
         WHERE v.source_id = @sourceId
           AND v.transcript_status IN ('captions','whisper')
           AND EXISTS (
               SELECT 1
                 FROM content_transcripts t
                WHERE t.video_id = v.id)
           -- Why: exclude already-distilled videos so they don't linger in the pending list after
           -- distill/approve/publish. A successful distill writes content_distill_status='distilled'
           -- (ContentKbOrchestrator), the same marker the badge resolver's site_index row coincides
           -- with. 'failed', 'skipped_over_cap', and 'filtered' are intentionally NOT excluded.
           AND (ds.status IS NULL OR ds.status <> 'distilled')
         ORDER BY v.id;
        """;

    private const string UpdateTranscriptStatusSql = """
        UPDATE content_videos
           SET transcript_status = @status
         WHERE id = @videoId;
        """;

    private const string InsertVideoSql = """
        INSERT INTO content_videos (
          source_id,
          youtube_video_id,
          rss_guid,
          title,
          video_url,
          published_utc,
          transcript_status)
        VALUES (
          @sourceId,
          @youtubeVideoId,
          @rssGuid,
          @title,
          @videoUrl,
          @publishedUtc,
          @transcriptStatus)
        RETURNING id;
        """;

    private const string InsertTranscriptSql = """
        INSERT INTO content_transcripts (video_id, source, body)
        VALUES (@videoId, @source, @body)
        RETURNING id;
        """;

    private const string GetLatestTranscriptSql = """
        SELECT body,
               source
          FROM content_transcripts
         WHERE video_id = @videoId
         ORDER BY id DESC
         LIMIT 1;
        """;

    private const string InsertSummarySql = """
        INSERT INTO content_summaries (video_id, body)
        VALUES (@videoId, @body)
        RETURNING id;
        """;

    private const string InsertClipSql = """
        INSERT INTO content_clips (video_id, timestamp_s, excerpt, sort_order)
        VALUES (@videoId, @timestampS, @excerpt, @sortOrder)
        RETURNING id;
        """;

    private const string InsertTagSql = """
        INSERT INTO content_tags (video_id, dimension, tag_value)
        VALUES (@videoId, @dimension, @tagValue)
        RETURNING id;
        """;

    private const string CountTranscriptsByVideoSql = """
        SELECT COUNT(*)
          FROM content_transcripts
         WHERE video_id = @videoId;
        """;

    private const string CountSummariesByVideoSql = """
        SELECT COUNT(*)
          FROM content_summaries
         WHERE video_id = @videoId;
        """;

    private const string CountClipsByVideoSql = """
        SELECT COUNT(*)
          FROM content_clips
         WHERE video_id = @videoId;
        """;

    private const string CountTagsByVideoSql = """
        SELECT COUNT(*)
          FROM content_tags
         WHERE video_id = @videoId;
        """;

    private const string ClearDistillOutputSql = """
        DELETE FROM content_summaries
         WHERE video_id = @videoId;
        DELETE FROM content_clips
         WHERE video_id = @videoId;
        DELETE FROM content_tags
         WHERE video_id = @videoId;
        """;

    private const string GetDistillStatusSql = """
        SELECT status
          FROM content_distill_status
         WHERE video_id = @videoId;
        """;

    private const string PostgresSetDistillStatusSql = """
        INSERT INTO content_distill_status (video_id, status, updated_utc, reason)
        VALUES (@videoId, @status, @updatedUtc, @reason)
        ON CONFLICT (video_id) DO UPDATE
           SET status = EXCLUDED.status,
               updated_utc = EXCLUDED.updated_utc,
               reason = EXCLUDED.reason;
        """;

    private const string SqliteSetDistillStatusSql = """
        INSERT INTO content_distill_status (video_id, status, updated_utc, reason)
        VALUES (@videoId, @status, @updatedUtc, @reason)
        ON CONFLICT(video_id) DO UPDATE
           SET status = excluded.status,
               updated_utc = excluded.updated_utc,
               reason = excluded.reason;
        """;

    private const string DistillStatusDistilled = "distilled";
    private const string DistillStatusSkippedOverCap = "skipped_over_cap";
    private const string DistillStatusFailed = "failed";
    private const string DistillStatusFiltered = "filtered";

    // Why: content_distill_status supersedes derived artifact/index idempotency
    // (review HIGH-3), and a new IF-NOT-EXISTS table is schema-safe for UAT dbs.
    private const string PostgresCreateTableSql = """
        CREATE TABLE IF NOT EXISTS content_videos (
          id                BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
          source_id         BIGINT NOT NULL REFERENCES content_sources(id) ON DELETE CASCADE,
          youtube_video_id  TEXT NULL,
          rss_guid          TEXT NULL,
          title             TEXT NOT NULL,
          video_url         TEXT NOT NULL,
          published_utc     TIMESTAMPTZ NULL,
          transcript_status TEXT NOT NULL DEFAULT 'pending' CHECK (transcript_status IN ('pending','captions','whisper','failed','skipped_over_cap','skipped_no_captions')),
          created_utc       TIMESTAMPTZ NOT NULL DEFAULT now(),
          UNIQUE (youtube_video_id),
          UNIQUE (rss_guid),
          CHECK ((youtube_video_id IS NOT NULL) <> (rss_guid IS NOT NULL))
        );
        CREATE TABLE IF NOT EXISTS content_distill_status (
          video_id    BIGINT PRIMARY KEY REFERENCES content_videos(id) ON DELETE CASCADE,
          status      TEXT NOT NULL CHECK (status IN ('distilled','skipped_over_cap','failed','filtered')),
          updated_utc TIMESTAMPTZ NOT NULL DEFAULT now(),
          reason      TEXT
        );
        CREATE TABLE IF NOT EXISTS content_transcripts (
          id          BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
          video_id    BIGINT NOT NULL REFERENCES content_videos(id) ON DELETE CASCADE,
          source      TEXT NOT NULL CHECK (source IN ('captions','whisper')),
          body        TEXT NOT NULL,
          created_utc TIMESTAMPTZ NOT NULL DEFAULT now()
        );
        CREATE TABLE IF NOT EXISTS content_summaries (
          id          BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
          video_id    BIGINT NOT NULL REFERENCES content_videos(id) ON DELETE CASCADE,
          body        TEXT NOT NULL,
          created_utc TIMESTAMPTZ NOT NULL DEFAULT now()
        );
        CREATE TABLE IF NOT EXISTS content_clips (
          id          BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
          video_id    BIGINT NOT NULL REFERENCES content_videos(id) ON DELETE CASCADE,
          timestamp_s INT NOT NULL,
          excerpt     TEXT NOT NULL,
          sort_order  INT NOT NULL DEFAULT 0
        );
        CREATE TABLE IF NOT EXISTS content_tags (
          id        BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
          video_id  BIGINT NOT NULL REFERENCES content_videos(id) ON DELETE CASCADE,
          dimension TEXT NOT NULL CHECK (dimension IN ('archetype','bracket','card_category')),
          tag_value TEXT NOT NULL,
          UNIQUE (video_id, dimension, tag_value)
        );
        CREATE INDEX IF NOT EXISTS ix_content_videos_source_id       ON content_videos(source_id);
        CREATE INDEX IF NOT EXISTS ix_content_transcripts_video_id   ON content_transcripts(video_id);
        CREATE INDEX IF NOT EXISTS ix_content_summaries_video_id     ON content_summaries(video_id);
        CREATE INDEX IF NOT EXISTS ix_content_clips_video_id         ON content_clips(video_id);
        CREATE INDEX IF NOT EXISTS ix_content_tags_video_id          ON content_tags(video_id);
        """;

    private const string SqliteCreateTableSql = """
        CREATE TABLE IF NOT EXISTS content_videos (
          id                INTEGER PRIMARY KEY AUTOINCREMENT,
          source_id         INTEGER NOT NULL REFERENCES content_sources(id) ON DELETE CASCADE,
          youtube_video_id  TEXT NULL,
          rss_guid          TEXT NULL,
          title             TEXT NOT NULL,
          video_url         TEXT NOT NULL,
          published_utc     TEXT NULL,
          transcript_status TEXT NOT NULL DEFAULT 'pending' CHECK (transcript_status IN ('pending','captions','whisper','failed','skipped_over_cap','skipped_no_captions')),
          created_utc       TEXT NOT NULL DEFAULT (datetime('now')),
          UNIQUE (youtube_video_id),
          UNIQUE (rss_guid),
          CHECK ((youtube_video_id IS NOT NULL) <> (rss_guid IS NOT NULL))
        );
        CREATE TABLE IF NOT EXISTS content_distill_status (
          video_id    INTEGER PRIMARY KEY REFERENCES content_videos(id) ON DELETE CASCADE,
          status      TEXT NOT NULL CHECK (status IN ('distilled','skipped_over_cap','failed','filtered')),
          updated_utc TEXT NOT NULL DEFAULT (datetime('now')),
          reason      TEXT
        );
        CREATE TABLE IF NOT EXISTS content_transcripts (
          id          INTEGER PRIMARY KEY AUTOINCREMENT,
          video_id    INTEGER NOT NULL REFERENCES content_videos(id) ON DELETE CASCADE,
          source      TEXT NOT NULL CHECK (source IN ('captions','whisper')),
          body        TEXT NOT NULL,
          created_utc TEXT NOT NULL DEFAULT (datetime('now'))
        );
        CREATE TABLE IF NOT EXISTS content_summaries (
          id          INTEGER PRIMARY KEY AUTOINCREMENT,
          video_id    INTEGER NOT NULL REFERENCES content_videos(id) ON DELETE CASCADE,
          body        TEXT NOT NULL,
          created_utc TEXT NOT NULL DEFAULT (datetime('now'))
        );
        CREATE TABLE IF NOT EXISTS content_clips (
          id          INTEGER PRIMARY KEY AUTOINCREMENT,
          video_id    INTEGER NOT NULL REFERENCES content_videos(id) ON DELETE CASCADE,
          timestamp_s INTEGER NOT NULL,
          excerpt     TEXT NOT NULL,
          sort_order  INTEGER NOT NULL DEFAULT 0
        );
        CREATE TABLE IF NOT EXISTS content_tags (
          id        INTEGER PRIMARY KEY AUTOINCREMENT,
          video_id  INTEGER NOT NULL REFERENCES content_videos(id) ON DELETE CASCADE,
          dimension TEXT NOT NULL CHECK (dimension IN ('archetype','bracket','card_category')),
          tag_value TEXT NOT NULL,
          UNIQUE (video_id, dimension, tag_value)
        );
        CREATE INDEX IF NOT EXISTS ix_content_videos_source_id       ON content_videos(source_id);
        CREATE INDEX IF NOT EXISTS ix_content_transcripts_video_id   ON content_transcripts(video_id);
        CREATE INDEX IF NOT EXISTS ix_content_summaries_video_id     ON content_summaries(video_id);
        CREATE INDEX IF NOT EXISTS ix_content_clips_video_id         ON content_clips(video_id);
        CREATE INDEX IF NOT EXISTS ix_content_tags_video_id          ON content_tags(video_id);
        """;

    private async Task<IReadOnlyList<PendingDistillVideoRow>> QueryPendingDistillRowsAsync(
        long sourceId,
        CancellationToken cancellationToken)
    {
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        // Why: source-scoped so a video is only ever distilled under its own
        // source slug and a disabled source's videos are skipped by the caller (HIGH-2).
        var rows = await connection.QueryAsync<PendingDistillVideoRow>(new CommandDefinition(
            ListVideosPendingDistillSql,
            new { sourceId },
            cancellationToken: cancellationToken)).ConfigureAwait(false);
        return rows.ToList();
    }

    /// <summary>Maps pending video rows into content videos selected for transcript distillation.</summary>
    private sealed record PendingDistillVideoRow
    {
        public required long Id { get; init; }

        public required long SourceId { get; init; }

        public string? YoutubeVideoId { get; init; }

        public string? RssGuid { get; init; }

        public required string Title { get; init; }

        public required string VideoUrl { get; init; }

        public DateTimeOffset? PublishedUtc { get; init; }

        public required string TranscriptStatus { get; init; }

        public required DateTimeOffset CreatedUtc { get; init; }

        public string? DistillStatus { get; init; }

        public string? DistillReason { get; init; }

        public ContentVideo ToContentVideo()
            => new()
            {
                Id = Id,
                SourceId = SourceId,
                YoutubeVideoId = YoutubeVideoId,
                RssGuid = RssGuid,
                Title = Title,
                VideoUrl = VideoUrl,
                PublishedUtc = PublishedUtc,
                TranscriptStatus = TranscriptStatus,
                CreatedUtc = CreatedUtc,
            };

        public PendingDistillProjection ToPendingDistillProjection()
            => new()
            {
                YoutubeVideoId = YoutubeVideoId,
                Title = Title,
                VideoUrl = VideoUrl,
                PublishedUtc = PublishedUtc,
                DistillStatus = DistillStatus,
                DistillReason = DistillReason,
            };
    }
}
