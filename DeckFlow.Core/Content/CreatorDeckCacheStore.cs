using System.Data.Common;
using System.Text.Json;
using Dapper;
using DeckFlow.Core.Models;
using DeckFlow.Core.Storage;

namespace DeckFlow.Core.Content;

/// <summary>
/// Default implementation of <see cref="ICreatorDeckCacheStore"/> for creator-scoped Archidekt deck caches.
/// </summary>
public sealed partial class CreatorDeckCacheStore : ICreatorDeckCacheStore, ICreatorDeckCurationStore, ICreatorCardTagCache
{
    private readonly RelationalDatabaseConnection _connectionInfo;
    private readonly ICreatorSuppressionStore? _suppressionStore;
    private readonly ICreatorSuppressionFilter? _suppressionFilter;
    private readonly Func<CancellationToken, Task<DbConnection>>? _connectionFactoryOverride;
    private readonly SemaphoreSlim _schemaGate = new(1, 1);
    private volatile bool _schemaReady;

    /// <summary>
    /// Creates a SQLite-backed creator deck-cache store using the file at <paramref name="databasePath"/>.
    /// </summary>
    /// <param name="databasePath">Path to the SQLite file.</param>
    /// <param name="suppressionStore">Creator suppression dependency.</param>
    /// <param name="identityResolver">Optional creator identity resolver.</param>
    public CreatorDeckCacheStore(string databasePath, ICreatorSuppressionStore? suppressionStore = null, Lazy<ICreatorIdentityResolver>? identityResolver = null)
        : this(databasePath, connectionFactoryOverride: null, suppressionStore: suppressionStore, identityResolver: identityResolver) { }

    /// <summary>
    /// Test-seam constructor: injects a connection-factory override so tests can wrap the real
    /// connection with a recording double and assert the exact SQL issued.
    /// The public constructor passes <c>null</c> and behaves exactly as production.
    /// </summary>
    /// <param name="databasePath">Path to the SQLite file.</param>
    /// <param name="connectionFactoryOverride">
    /// Optional connection factory used by <see cref="OpenConnectionAsync"/> in place of the live one.
    /// </param>
    /// <param name="suppressionStore">Creator suppression dependency.</param>
    /// <param name="identityResolver">Optional creator identity resolver.</param>
    internal CreatorDeckCacheStore(
        string databasePath,
        Func<CancellationToken, Task<DbConnection>>? connectionFactoryOverride,
        ICreatorSuppressionStore? suppressionStore = null,
        Lazy<ICreatorIdentityResolver>? identityResolver = null)
    {
        _connectionInfo = SqliteStoreConnection.Create(databasePath);
        _suppressionStore = suppressionStore;
        _suppressionFilter = CreatorSuppressionFilter.CreateOrNull(suppressionStore, identityResolver);
        _connectionFactoryOverride = connectionFactoryOverride;
    }

    /// <inheritdoc />
    public async Task EnsureSchemaAsync(CancellationToken cancellationToken = default)
    {
        if (_schemaReady) return;
        await _schemaGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_schemaReady) return;
            await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var create = connection.CreateCommand();
            create.CommandText = SqliteCreateTableSql;
            await create.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            var hasPlatform = await connection.ExecuteScalarAsync<int>(new CommandDefinition(
                "SELECT EXISTS (SELECT 1 FROM pragma_table_info('creator_deck_cache') WHERE name = 'platform');",
                cancellationToken: cancellationToken)).ConfigureAwait(false);
            if (hasPlatform == 0)
            {
                await TryAddPlatformColumnAsync(connection, cancellationToken).ConfigureAwait(false);
            }

            // Why: source-store cleanup uses the presence of this table to infer that platform exists.
            await connection.ExecuteAsync(new CommandDefinition(
                SqliteCreateMembershipTableSql,
                cancellationToken: cancellationToken)).ConfigureAwait(false);
            var hasDeckName = await connection.ExecuteScalarAsync<int>(new CommandDefinition(
                "SELECT EXISTS (SELECT 1 FROM pragma_table_info('creator_deck_cache') WHERE name = 'deck_name');",
                cancellationToken: cancellationToken)).ConfigureAwait(false);
            if (hasDeckName == 0)
            {
                await CreatorSchemaColumns.TryAddColumnAsync(
                    connection, "ALTER TABLE creator_deck_cache ADD COLUMN deck_name TEXT NULL;", cancellationToken).ConfigureAwait(false);
            }

            await connection.ExecuteAsync(new CommandDefinition(
                SqliteCreateCurationTablesSql,
                cancellationToken: cancellationToken)).ConfigureAwait(false);
            await connection.ExecuteAsync(new CommandDefinition(
                SqliteCreateCardTagTableSql,
                cancellationToken: cancellationToken)).ConfigureAwait(false);
            _schemaReady = true;
        }
        finally
        {
            _schemaGate.Release();
        }
    }

    /// <inheritdoc />
    public async Task UpsertAsync(CreatorDeckCacheEntry entry, CancellationToken cancellationToken = default)
    {
        var parameters = CreateUpsertParameters(entry);
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await WriteCacheRowAsync(connection, transaction, parameters, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<string, int>> CountByCreatorAsync(CancellationToken cancellationToken = default)
    {
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await connection.QueryAsync<(string CreatorSlug, int DeckCount)>(new CommandDefinition(
            """
            SELECT creator_slug, COUNT(*)
              FROM creator_deck_cache
             GROUP BY creator_slug;
            """,
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (creatorSlug, deckCount) in rows)
        {
            // Why: The filter resolves creator identities and suppression aliases beyond this table.
            if (_suppressionFilter is null
                || !await _suppressionFilter.IsSuppressedAsync(creatorSlug, cancellationToken).ConfigureAwait(false))
            {
                counts.Add(creatorSlug, deckCount);
            }
        }

        return counts;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<CreatorDeckCacheEntry>> GetByCreatorAsync(string creatorSlug, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(creatorSlug);
        if (_suppressionFilter is not null
            && await _suppressionFilter.IsSuppressedAsync(creatorSlug, cancellationToken).ConfigureAwait(false))
        {
            return Array.Empty<CreatorDeckCacheEntry>();
        }

        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await connection.QueryAsync<CreatorDeckCacheReadModel>(new CommandDefinition(
            """
            SELECT creator_slug AS CreatorSlug,
                   deck_id AS DeckId,
                   platform AS Platform,
                   deck_name AS DeckName,
                   content_hash AS ContentHash,
                   folder_id AS FolderId,
                   folder_name AS FolderName,
                   size AS Size,
                   confidence_marker AS ConfidenceMarker,
                   entries_json AS EntriesJson,
                   cached_utc AS CachedUtc
              FROM creator_deck_cache
             WHERE creator_slug = @creatorSlug
             ORDER BY deck_id;
            """,
            new { creatorSlug },
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        return rows.Select(ToEntry).ToArray();
    }

    /// <inheritdoc />
    public async Task<string?> GetContentHashAsync(string creatorSlug, string deckId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(creatorSlug);
        ArgumentException.ThrowIfNullOrWhiteSpace(deckId);
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await connection.QuerySingleOrDefaultAsync<string?>(new CommandDefinition(
            """
            SELECT content_hash
              FROM creator_deck_cache
             WHERE creator_slug = @creatorSlug
               AND deck_id = @deckId;
            """,
            new
            {
                creatorSlug,
                deckId
            },
            cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<int> DeleteByCreatorAsync(CreatorIdentity identity, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(identity);
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);
        var slugKeys = identity.FolderSlugs.Append(identity.CanonicalSlug).Distinct().ToArray();
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await connection.ExecuteAsync(new CommandDefinition(
            "DELETE FROM creator_deck_membership WHERE creator_slug IN @slugKeys;",
            new { slugKeys },
            transaction,
            cancellationToken: cancellationToken)).ConfigureAwait(false);
        const string predicate = "WHERE creator_slug IN @slugKeys";
        var parameters = new { slugKeys };
        await CreatorDeckCurationCommands.DeleteForCreatorAsync(
            connection, transaction, predicate, parameters, cancellationToken).ConfigureAwait(false);
        var count = await connection.ExecuteAsync(new CommandDefinition(
            $"DELETE FROM creator_deck_cache {predicate};", parameters, transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return count;
    }

    /// <inheritdoc />
    public async Task<int> DeleteExceptAsync(string creatorSlug, IReadOnlyCollection<string> keepDeckIds, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(creatorSlug);
        ArgumentNullException.ThrowIfNull(keepDeckIds);
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);
        var deckIds = keepDeckIds.ToArray();
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var predicate = deckIds.Length == 0
            ? "WHERE creator_slug = @creatorSlug"
            : "WHERE creator_slug = @creatorSlug AND deck_id NOT IN @deckIds";
        var manualExemption = await CreatorDeckCurationCommands.GetManualExemptionAsync(
            connection, transaction, cancellationToken).ConfigureAwait(false);
        var parameters = new { creatorSlug, deckIds };
        await connection.ExecuteAsync(new CommandDefinition(
            $"DELETE FROM creator_deck_membership AS target {predicate} {manualExemption};",
            parameters,
            transaction,
            cancellationToken: cancellationToken)).ConfigureAwait(false);
        var count = await CreatorDeckCurationCommands.DeleteCacheRowsAsync(
            connection, transaction, predicate + manualExemption, parameters, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return count;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<CreatorDeckMembership>> GetMembershipsAsync(string creatorSlug, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(creatorSlug);
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var memberships = await connection.QueryAsync<CreatorDeckMembership>(new CommandDefinition(
            """
            SELECT platform AS Platform,
                   account_username AS AccountUsername,
                   deck_id AS DeckId
              FROM creator_deck_membership
             WHERE creator_slug = @creatorSlug
             ORDER BY platform, account_username, deck_id;
            """,
            new { creatorSlug },
            cancellationToken: cancellationToken)).ConfigureAwait(false);
        return memberships.AsList();
    }

    /// <inheritdoc />
    public async Task ClaimLegacyRowsAsync(string creatorSlug, string primaryPlatform, string primaryUsername, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(creatorSlug);
        ArgumentException.ThrowIfNullOrWhiteSpace(primaryPlatform);
        ArgumentException.ThrowIfNullOrWhiteSpace(primaryUsername);
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var accountGuard = await GetAccountGuardAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
        var parameters = new { creatorSlug, platform = CreatorAccountNames.NormalizePlatform(primaryPlatform), accountUsername = primaryUsername };

        // Why: both statements see the same account and legacy rows, so a removed primary leaves the rows unclaimed.
        await connection.ExecuteAsync(new CommandDefinition(
            $$"""
            INSERT OR IGNORE INTO creator_deck_membership (creator_slug, platform, account_username, deck_id)
            SELECT @creatorSlug, @platform, @accountUsername, deck_id
              FROM creator_deck_cache
             WHERE creator_slug = @creatorSlug
               AND platform IS NULL
               {{accountGuard}};
            DELETE FROM creator_skipped_deck
             WHERE creator_slug = @creatorSlug AND platform = @platform
               AND deck_id IN (
                   SELECT deck_id FROM creator_deck_cache
                    WHERE creator_slug = @creatorSlug AND platform IS NULL
               )
               {{accountGuard}};
            UPDATE creator_deck_selection
               SET platform = @platform
             WHERE creator_slug = @creatorSlug
               AND deck_id IN (
                   SELECT deck_id FROM creator_deck_cache
                    WHERE creator_slug = @creatorSlug AND platform IS NULL
               )
               {{accountGuard}};
            UPDATE creator_deck_cache
               SET platform = @platform
             WHERE creator_slug = @creatorSlug
               AND platform IS NULL
               {{accountGuard}};
            """,
            parameters,
            transaction,
            cancellationToken: cancellationToken)).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<bool> UpsertForAccountAsync(CreatorDeckCacheEntry entry, string accountUsername, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentException.ThrowIfNullOrWhiteSpace(entry.Platform);
        ArgumentException.ThrowIfNullOrWhiteSpace(accountUsername);
        var parameters = CreateUpsertParameters(entry);
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var accountGuard = await GetAccountGuardAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
        var membership = new
        {
            creatorSlug = entry.CreatorSlug,
            deckId = entry.DeckId,
            platform = CreatorAccountNames.NormalizePlatform(entry.Platform),
            accountUsername
        };

        // Why: a removed account must leave the cache row and its memberships untouched, even for an existing deck.
        var accountExists = await connection.ExecuteScalarAsync<int>(new CommandDefinition(
            $"SELECT 1 WHERE 1 = 1 {accountGuard};",
            membership,
            transaction,
            cancellationToken: cancellationToken)).ConfigureAwait(false);
        if (accountExists == 0)
        {
            return false;
        }

        if (!await WriteCacheRowAsync(connection, transaction, parameters, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        await connection.ExecuteAsync(new CommandDefinition(
            $$"""
            INSERT OR IGNORE INTO creator_deck_membership (creator_slug, platform, account_username, deck_id)
            SELECT @creatorSlug, @platform, @accountUsername, @deckId
             WHERE 1 = 1 {{accountGuard}};
            """,
            membership,
            transaction,
            cancellationToken: cancellationToken)).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <inheritdoc />
    public async Task AttributeAsync(string creatorSlug, string platform, string accountUsername, IReadOnlyCollection<string> deckIds, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(creatorSlug);
        ArgumentException.ThrowIfNullOrWhiteSpace(platform);
        ArgumentException.ThrowIfNullOrWhiteSpace(accountUsername);
        ArgumentNullException.ThrowIfNull(deckIds);
        if (deckIds.Count == 0)
        {
            return;
        }

        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var accountGuard = await GetAccountGuardAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
        await connection.ExecuteAsync(new CommandDefinition(
            $$"""
            INSERT OR IGNORE INTO creator_deck_membership (creator_slug, platform, account_username, deck_id)
            SELECT @creatorSlug, @platform, @accountUsername, deck_id
              FROM creator_deck_cache
             WHERE creator_slug = @creatorSlug
               AND platform = @platform
               AND deck_id IN @deckIds
               {{accountGuard}};
            """,
            new { creatorSlug, platform = CreatorAccountNames.NormalizePlatform(platform), accountUsername, deckIds },
            transaction,
            cancellationToken: cancellationToken)).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<int> PruneAccountAsync(string creatorSlug, string platform, string accountUsername, IReadOnlyCollection<string> keepDeckIds, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(creatorSlug);
        ArgumentException.ThrowIfNullOrWhiteSpace(platform);
        ArgumentException.ThrowIfNullOrWhiteSpace(accountUsername);
        ArgumentNullException.ThrowIfNull(keepDeckIds);
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await CreatorDeckMembershipCommands.DeleteUnlistedAsync(
            connection, transaction, creatorSlug, platform, accountUsername, keepDeckIds, cancellationToken).ConfigureAwait(false);
        var deleted = await CreatorDeckMembershipCommands.SweepOrphansAsync(
            connection, transaction, creatorSlug, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return deleted;
    }

    private static async Task<string> GetAccountGuardAsync(
        DbConnection connection,
        DbTransaction transaction,
        CancellationToken cancellationToken = default)
    {
        // Why: cache-only databases have no account table, so they can record memberships without the guard.
        var hasAccounts = await CreatorDeckMembershipCommands.TableExistsAsync(
            connection, transaction, "creator_profile_account", cancellationToken).ConfigureAwait(false);
        return hasAccounts
            ? """
              AND EXISTS (
                  SELECT 1
                    FROM creator_profile_account
                   WHERE slug = @creatorSlug
                     AND platform = @platform COLLATE NOCASE
                     AND username = @accountUsername COLLATE NOCASE
              )
              """
            : string.Empty;
    }

    internal static Task TryAddPlatformColumnAsync(DbConnection connection, CancellationToken cancellationToken = default)
    {
        return CreatorSchemaColumns.TryAddColumnAsync(
            connection, "ALTER TABLE creator_deck_cache ADD COLUMN platform TEXT NULL;", cancellationToken);
    }

    private static DynamicParameters CreateUpsertParameters(CreatorDeckCacheEntry entry, bool preserveFolders = false)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentException.ThrowIfNullOrWhiteSpace(entry.CreatorSlug);
        ArgumentException.ThrowIfNullOrWhiteSpace(entry.DeckId);
        ArgumentException.ThrowIfNullOrWhiteSpace(entry.ContentHash);
        ArgumentException.ThrowIfNullOrWhiteSpace(entry.ConfidenceMarker);
        ArgumentNullException.ThrowIfNull(entry.Entries);

        var parameters = new DynamicParameters();
        parameters.Add("creatorSlug", entry.CreatorSlug);
        parameters.Add("deckId", entry.DeckId);
        parameters.Add("platform", entry.Platform is null ? null : CreatorAccountNames.NormalizePlatform(entry.Platform));
        parameters.Add("deckName", entry.DeckName);
        parameters.Add("preserveFolders", preserveFolders);
        parameters.Add("contentHash", entry.ContentHash);
        parameters.Add("folderId", entry.FolderId);
        parameters.Add("folderName", entry.FolderName);
        parameters.Add("size", entry.Size);
        parameters.Add("confidenceMarker", entry.ConfidenceMarker);
        parameters.Add("entriesJson", JsonSerializer.Serialize(entry.Entries));
        parameters.Add("cachedUtc", entry.CachedUtc);
        return parameters;
    }

    private async Task<DbConnection> OpenConnectionAsync(CancellationToken cancellationToken)
    {
        if (_connectionFactoryOverride is not null)
        {
            return await _connectionFactoryOverride(cancellationToken).ConfigureAwait(false);
        }

        return await _connectionInfo.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
    }

    private static CreatorDeckCacheEntry ToEntry(CreatorDeckCacheReadModel row)
    {
        var entries = JsonSerializer.Deserialize<List<DeckEntry>>(row.EntriesJson) ?? [];
        return new CreatorDeckCacheEntry
        {
            CreatorSlug = row.CreatorSlug,
            DeckId = row.DeckId,
            Platform = row.Platform,
            DeckName = row.DeckName,
            ContentHash = row.ContentHash,
            FolderId = row.FolderId,
            FolderName = row.FolderName,
            Size = row.Size,
            ConfidenceMarker = row.ConfidenceMarker,
            Entries = entries,
            CachedUtc = row.CachedUtc
        };
    }

    /// <summary>Maps cached creator deck rows before their entry JSON is restored into deck entries.</summary>
    private sealed record CreatorDeckCacheReadModel
    {
        public required string CreatorSlug { get; init; }

        public required string DeckId { get; init; }

        public string? Platform { get; init; }

        public string? DeckName { get; init; }

        public required string ContentHash { get; init; }

        public int? FolderId { get; init; }

        public string? FolderName { get; init; }

        public required int Size { get; init; }

        public required string ConfidenceMarker { get; init; }

        public required string EntriesJson { get; init; }

        public required DateTimeOffset CachedUtc { get; init; }
    }

    // Why: platform-bearing writes cannot change deck identity. Legacy writers can still refresh content.
    private const string UpsertSql = """
        INSERT INTO creator_deck_cache (
            creator_slug,
            deck_id,
            platform,
            deck_name,
            content_hash,
            folder_id,
            folder_name,
            size,
            confidence_marker,
            entries_json,
            cached_utc)
        VALUES (
            @creatorSlug,
            @deckId,
            @platform,
            @deckName,
            @contentHash,
            @folderId,
            @folderName,
            @size,
            @confidenceMarker,
            @entriesJson,
            @cachedUtc)
        ON CONFLICT (creator_slug, deck_id) DO UPDATE
        SET content_hash = EXCLUDED.content_hash,
            deck_name = COALESCE(EXCLUDED.deck_name, creator_deck_cache.deck_name),
            folder_id = CASE WHEN @preserveFolders THEN COALESCE(creator_deck_cache.folder_id, EXCLUDED.folder_id) ELSE EXCLUDED.folder_id END,
            folder_name = CASE WHEN @preserveFolders THEN COALESCE(creator_deck_cache.folder_name, EXCLUDED.folder_name) ELSE EXCLUDED.folder_name END,
            size = EXCLUDED.size,
            confidence_marker = EXCLUDED.confidence_marker,
            entries_json = EXCLUDED.entries_json,
            cached_utc = EXCLUDED.cached_utc
        WHERE EXCLUDED.platform IS NULL OR creator_deck_cache.platform = EXCLUDED.platform;
        """;

    private const string SqliteCreateMembershipTableSql = """
        CREATE TABLE IF NOT EXISTS creator_deck_membership (
            creator_slug TEXT NOT NULL,
            platform TEXT NOT NULL COLLATE NOCASE,
            account_username TEXT NOT NULL COLLATE NOCASE,
            deck_id TEXT NOT NULL,
            PRIMARY KEY (creator_slug, platform, account_username, deck_id)
        );
        CREATE INDEX IF NOT EXISTS ix_creator_deck_membership_slug_deck
            ON creator_deck_membership (creator_slug, deck_id);
        """;

    private const string SqliteCreateTableSql = """
        CREATE TABLE IF NOT EXISTS creator_deck_cache (
            creator_slug TEXT NOT NULL,
            deck_id TEXT NOT NULL,
            content_hash TEXT NOT NULL,
            folder_id INTEGER NULL,
            folder_name TEXT NULL,
            size INTEGER NOT NULL,
            confidence_marker TEXT NOT NULL,
            entries_json TEXT NOT NULL,
            cached_utc TEXT NOT NULL DEFAULT (datetime('now')),
            PRIMARY KEY (creator_slug, deck_id)
        );
        """;
}
