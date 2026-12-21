using System.Data.Common;
using System.Text.Json;
using Dapper;
using DeckFlow.Core.Storage;

namespace DeckFlow.Core.Content;

/// <summary>
/// Default implementation of <see cref="ICreatorProfileSourceStore"/> for creator crawl-source mappings.
/// </summary>
public sealed class CreatorProfileSourceStore : ICreatorProfileSourceStore
{
    private readonly RelationalDatabaseConnection _connectionInfo;
    private readonly Func<CancellationToken, Task<DbConnection>>? _connectionFactoryOverride;
    private readonly SemaphoreSlim _schemaGate = new(1, 1);
    private volatile bool _schemaReady;

    /// <summary>
    /// Creates a SQLite-backed creator profile-source store using the file at <paramref name="databasePath"/>.
    /// </summary>
    /// <param name="databasePath">Path to the SQLite file.</param>
    public CreatorProfileSourceStore(string databasePath)
        : this(databasePath, connectionFactoryOverride: null) { }

    /// <summary>
    /// Test-seam constructor: injects a connection-factory override so tests can wrap the real
    /// connection with a recording double and assert the exact SQL issued.
    /// The public constructor passes <c>null</c> and behaves exactly as production.
    /// </summary>
    /// <param name="databasePath">Path to the SQLite file.</param>
    /// <param name="connectionFactoryOverride">
    /// Optional connection factory used by <see cref="OpenConnectionAsync"/> in place of the live one.
    /// </param>
    internal CreatorProfileSourceStore(
        string databasePath,
        Func<CancellationToken, Task<DbConnection>>? connectionFactoryOverride)
    {
        _connectionInfo = SqliteStoreConnection.Create(databasePath);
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
            await EnsureDisplayNameColumnAsync(connection, cancellationToken).ConfigureAwait(false);
            _schemaReady = true;
        }
        finally
        {
            _schemaGate.Release();
        }
    }

    /// <inheritdoc />
    public async Task UpsertAsync(CreatorProfileSource source, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(source.Slug);
        ArgumentException.ThrowIfNullOrWhiteSpace(source.Platform);
        ArgumentException.ThrowIfNullOrWhiteSpace(source.ProfileUsername);
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);

        var parameters = new DynamicParameters();
        parameters.Add("slug", source.Slug);
        parameters.Add("platform", source.Platform);
        parameters.Add("profileUsername", source.ProfileUsername);
        parameters.Add("profileUrl", source.ProfileUrl);
        parameters.Add("displayName", source.DisplayName);
        parameters.Add("folderWeightsJson", SerializeFolderWeights(source.FolderWeights));
        parameters.Add("weightsUncurated", source.WeightsUncurated);
        parameters.Add("lastCrawledUtc", source.LastCrawledUtc);
        parameters.Add("updatedUtc", source.UpdatedUtc);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var existed = await connection.ExecuteScalarAsync<bool>(new CommandDefinition(
            SourceExistsSql, new { slug = source.Slug }, transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
        await connection.ExecuteAsync(new CommandDefinition(
            UpsertSql,
            parameters,
            transaction,
            cancellationToken: cancellationToken)).ConfigureAwait(false);
        if (existed)
        {
            // Why: The account key compares ASCII case-insensitively, but the crawler sends the stored spelling.
            await connection.ExecuteAsync(new CommandDefinition(
                """
                UPDATE creator_profile_account
                   SET username = @profileUsername
                 WHERE slug = @slug AND platform = lower(trim(@platform)) COLLATE NOCASE
                   AND username = @profileUsername COLLATE NOCASE
                   AND username <> @profileUsername COLLATE BINARY;
                """,
                new { slug = source.Slug, platform = source.Platform, profileUsername = source.ProfileUsername },
                transaction,
                cancellationToken: cancellationToken)).ConfigureAwait(false);
        }

        await EnsurePrimaryAsync(connection, transaction, source.Slug, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<CreatorProfileSource?> GetBySlugAsync(string slug, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(slug);
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var row = await connection.QuerySingleOrDefaultAsync<CreatorProfileSourceReadModel>(new CommandDefinition(
            $"""
            SELECT {CreatorProfileSourceReadColumns.SelectList}
              FROM creator_profile_source
             WHERE slug = @slug;
            """,
            new { slug },
            cancellationToken: cancellationToken)).ConfigureAwait(false);
        return row is null ? null : CreatorProfileSourceMapper.ToSource(row);
    }

    /// <inheritdoc />
    public async Task SetLastCrawledAsync(string slug, DateTimeOffset whenUtc, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(slug);
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await connection.ExecuteAsync(new CommandDefinition(
            """
            UPDATE creator_profile_source
               SET last_crawled_utc = @when
             WHERE slug = @slug;
            """,
            new { slug, when = whenUtc },
            cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<CreatorProfileAccount>> ListAccountsAsync(string slug, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(slug);

        return await WithPrimaryTransactionAsync(slug, (connection, transaction) =>
            ReadAccountsAsync(connection, transaction, slug, cancellationToken),
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task AddAccountAsync(CreatorProfileAccount account, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentException.ThrowIfNullOrWhiteSpace(account.Slug);
        ArgumentException.ThrowIfNullOrWhiteSpace(account.Platform);
        ArgumentException.ThrowIfNullOrWhiteSpace(account.Username);

        await WithPrimaryTransactionAsync(account.Slug, async (connection, transaction) =>
        {
            if (!await connection.ExecuteScalarAsync<bool>(new CommandDefinition(
                SourceExistsSql, new { slug = account.Slug }, transaction, cancellationToken: cancellationToken)).ConfigureAwait(false))
            {
                throw new DeckBuilderNotFoundException();
            }

            var added = await connection.ExecuteAsync(new CommandDefinition(
                AccountInsertSql + " ON CONFLICT (slug, platform, username) DO NOTHING;",
                account with { Platform = CreatorAccountNames.NormalizePlatform(account.Platform) },
                transaction,
                cancellationToken: cancellationToken)).ConfigureAwait(false);
            if (added == 0)
            {
                throw new AccountAlreadyExistsException();
            }

            return added;
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task ReplacePrimaryAccountAsync(string slug, string platform, string username, string? profileUrl, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(slug);
        ArgumentException.ThrowIfNullOrWhiteSpace(platform);
        ArgumentException.ThrowIfNullOrWhiteSpace(username);
        platform = CreatorAccountNames.NormalizePlatform(platform);

        await WithPrimaryTransactionAsync(slug, async (connection, transaction) =>
        {
            var accounts = await ReadAccountsAsync(connection, transaction, slug, cancellationToken).ConfigureAwait(false);
            var oldPrimary = accounts.FirstOrDefault(account => account.IsPrimary)
                ?? throw new DeckBuilderNotFoundException();
            var newPrimary = new CreatorProfileAccount
            {
                Slug = slug,
                Platform = platform,
                Username = username,
                ProfileUrl = profileUrl,
                AddedUtc = DateTimeOffset.UtcNow
            };
            await UpdatePrimaryAsync(connection, transaction, newPrimary, clearStamp: true, cancellationToken).ConfigureAwait(false);
            var updated = await connection.ExecuteAsync(new CommandDefinition(
                AccountInsertSql + """
                 ON CONFLICT (slug, platform, username) DO UPDATE
                 SET username = excluded.username, profile_url = excluded.profile_url, last_crawled_utc = NULL;
                """,
                newPrimary,
                transaction,
                cancellationToken: cancellationToken)).ConfigureAwait(false);

            // Why: Different ASCII casing still names the same account and owns the same memberships.
            if (!MatchesAccount(oldPrimary, platform, username))
            {
                await DeleteAccountAsync(connection, transaction, oldPrimary, cancellationToken).ConfigureAwait(false);
            }

            return updated;
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<bool> RemoveAccountAsync(string slug, string platform, string username, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(slug);
        ArgumentException.ThrowIfNullOrWhiteSpace(platform);
        ArgumentException.ThrowIfNullOrWhiteSpace(username);
        platform = platform.Trim(' ');

        return await WithPrimaryTransactionAsync(slug, async (connection, transaction) =>
        {
            var accounts = await ReadAccountsAsync(connection, transaction, slug, cancellationToken).ConfigureAwait(false);
            var removed = accounts.FirstOrDefault(account => MatchesAccount(account, platform, username));
            var removedCount = 0;
            if (removed is not null)
            {
                if (accounts.Count == 1)
                {
                    throw new LastAccountException();
                }

                if (removed.IsPrimary)
                {
                    // Why: Account reads put the primary first and order the survivors by when they were added.
                    await UpdatePrimaryAsync(connection, transaction, accounts[1], clearStamp: false, cancellationToken).ConfigureAwait(false);
                }

                removedCount = await DeleteAccountAsync(connection, transaction, removed, cancellationToken).ConfigureAwait(false);
            }

            return removedCount > 0;
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task SetAccountLastCrawledAsync(string slug, string platform, string username, DateTimeOffset? whenUtc, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(slug);
        ArgumentException.ThrowIfNullOrWhiteSpace(platform);
        ArgumentException.ThrowIfNullOrWhiteSpace(username);

        await WithPrimaryTransactionAsync(slug, (connection, transaction) =>
            connection.ExecuteAsync(new CommandDefinition(
                """
            UPDATE creator_profile_account
               SET last_crawled_utc = @whenUtc
             WHERE slug = @slug AND platform = lower(trim(@platform)) COLLATE NOCASE
               AND username = @username COLLATE NOCASE;
            """,
                new { slug, platform, username, whenUtc },
                transaction,
                cancellationToken: cancellationToken)),
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task ClearAccountsLastCrawledAsync(string slug, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(slug);

        await WithPrimaryTransactionAsync(slug, (connection, transaction) =>
            connection.ExecuteAsync(new CommandDefinition(
                "UPDATE creator_profile_account SET last_crawled_utc = NULL WHERE slug = @slug;",
                new { slug },
                transaction,
                cancellationToken: cancellationToken)),
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<CreatorProfileBuilderSummary>> ListBuildersAsync(CancellationToken cancellationToken = default)
    {
        return await WithPrimaryTransactionAsync(slug: null, async (connection, transaction) =>
        {
            var builders = await connection.QueryAsync<BuilderReadModel>(new CommandDefinition(
                "SELECT slug, display_name AS DisplayName, updated_utc AS UpdatedUtc FROM creator_profile_source ORDER BY slug;",
                transaction: transaction,
                cancellationToken: cancellationToken)).ConfigureAwait(false);
            var accounts = await ReadAccountsAsync(connection, transaction, slug: null, cancellationToken).ConfigureAwait(false);
            var bySlug = accounts.ToLookup(account => account.Slug, StringComparer.Ordinal);
            var summaries = builders.Select(builder =>
            {
                var builderAccounts = bySlug[builder.Slug].ToArray();
                return new CreatorProfileBuilderSummary
                {
                    Slug = builder.Slug,
                    DisplayName = builder.DisplayName,
                    Accounts = builderAccounts,
                    LastCrawledUtc = builderAccounts.Max(account => account.LastCrawledUtc),
                    UpdatedUtc = builder.UpdatedUtc
                };
            }).ToArray();
            return summaries;
        }, cancellationToken).ConfigureAwait(false);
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
            "DELETE FROM creator_profile_account WHERE slug IN @slugKeys;",
            new { slugKeys },
            transaction,
            cancellationToken: cancellationToken)).ConfigureAwait(false);
        var sql = "DELETE FROM creator_profile_source WHERE slug IN @slugKeys;";
        var count = await connection.ExecuteAsync(new CommandDefinition(sql, new { slugKeys }, transaction: transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return count;
    }

    private static async Task EnsureDisplayNameColumnAsync(DbConnection connection, CancellationToken cancellationToken)
    {
        var columns = await connection.QueryAsync<string>(new CommandDefinition(
            "SELECT name FROM pragma_table_info('creator_profile_source');",
            cancellationToken: cancellationToken)).ConfigureAwait(false);
        if (columns.Contains("display_name", StringComparer.OrdinalIgnoreCase))
        {
            return;
        }

        await CreatorSchemaColumns.TryAddColumnAsync(
            connection, "ALTER TABLE creator_profile_source ADD COLUMN display_name TEXT NULL;", cancellationToken).ConfigureAwait(false);
    }

    private async Task<T> WithPrimaryTransactionAsync<T>(
        string? slug,
        Func<DbConnection, DbTransaction, Task<T>> operation,
        CancellationToken cancellationToken)
    {
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await EnsurePrimaryAsync(connection, transaction, slug, cancellationToken).ConfigureAwait(false);
        var result = await operation(connection, transaction).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return result;
    }

    private static Task<int> EnsurePrimaryAsync(DbConnection connection, DbTransaction transaction, string? slug, CancellationToken cancellationToken)
    {
        var filter = slug is null ? "" : " WHERE slug = @slug";
        // Why: Copy the primary and its stamp together, even if the builder already has secondary accounts.
        return connection.ExecuteAsync(new CommandDefinition(
            """
            INSERT OR IGNORE INTO creator_profile_account
                (slug, platform, username, profile_url, last_crawled_utc, added_utc)
            SELECT slug, lower(trim(platform)), profile_username, profile_url, last_crawled_utc, updated_utc
              FROM creator_profile_source
            """ + filter,
            new { slug },
            transaction,
            cancellationToken: cancellationToken));
    }

    private static async Task<IReadOnlyList<CreatorProfileAccount>> ReadAccountsAsync(
        DbConnection connection, DbTransaction transaction, string? slug, CancellationToken cancellationToken)
    {
        var filter = slug is null ? "" : " WHERE s.slug = @slug";
        var accounts = await connection.QueryAsync<CreatorProfileAccount>(new CommandDefinition(
            """
            SELECT a.slug AS Slug, a.platform AS Platform, a.username AS Username, a.profile_url AS ProfileUrl,
                   a.last_crawled_utc AS LastCrawledUtc, a.added_utc AS AddedUtc,
                   (a.platform = lower(trim(s.platform)) COLLATE NOCASE
                    AND a.username = s.profile_username COLLATE NOCASE) AS IsPrimary
              FROM creator_profile_source s
              JOIN creator_profile_account a ON a.slug = s.slug
            """ + filter,
            new { slug },
            transaction,
            cancellationToken: cancellationToken)).ConfigureAwait(false);
        return accounts.OrderByDescending(account => account.IsPrimary)
            .ThenBy(account => account.AddedUtc)
            .ThenBy(account => account.Platform, StringComparer.Ordinal)
            .ThenBy(account => account.Username, StringComparer.Ordinal)
            .ToArray();
    }

    private static bool MatchesAccount(CreatorProfileAccount account, string platform, string username)
        => CreatorAccountNames.Equals(account.Platform, platform) && CreatorAccountNames.Equals(account.Username, username);

    private static Task<int> UpdatePrimaryAsync(
        DbConnection connection, DbTransaction transaction, CreatorProfileAccount account, bool clearStamp, CancellationToken cancellationToken)
        => connection.ExecuteAsync(new CommandDefinition(
            """
            UPDATE creator_profile_source
               SET platform = @Platform, profile_username = @Username, profile_url = @ProfileUrl,
                   last_crawled_utc = CASE WHEN @clearStamp THEN NULL ELSE last_crawled_utc END
             WHERE slug = @Slug;
            """,
            new { account.Slug, account.Platform, account.Username, account.ProfileUrl, clearStamp },
            transaction,
            cancellationToken: cancellationToken));

    private static async Task<int> DeleteAccountAsync(
        DbConnection connection, DbTransaction transaction, CreatorProfileAccount account, CancellationToken cancellationToken)
    {
        var removedCount = await connection.ExecuteAsync(new CommandDefinition(
            """
            DELETE FROM creator_profile_account
             WHERE slug = @Slug AND platform = @Platform COLLATE NOCASE AND username = @Username COLLATE NOCASE;
            """,
            account,
            transaction,
            cancellationToken: cancellationToken)).ConfigureAwait(false);
        // Why: A cleanup failure rolls back both the account deletion and any primary change.
        await CreatorDeckMembershipCommands.DeleteAccountAsync(
            connection, transaction, account.Slug, account.Platform, account.Username, account.IsPrimary, cancellationToken).ConfigureAwait(false);
        return removedCount;
    }

    private async Task<DbConnection> OpenConnectionAsync(CancellationToken cancellationToken)
    {
        if (_connectionFactoryOverride is not null)
        {
            return await _connectionFactoryOverride(cancellationToken).ConfigureAwait(false);
        }

        return await _connectionInfo.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
    }

    private static string? SerializeFolderWeights(IReadOnlyDictionary<int, double> folderWeights)
    {
        ArgumentNullException.ThrowIfNull(folderWeights);

        if (folderWeights.Count == 0)
        {
            return null;
        }

        return JsonSerializer.Serialize(folderWeights);
    }

    private const string UpsertSql = """
        INSERT INTO creator_profile_source (
            slug,
            platform,
            profile_username,
            profile_url,
            folder_weights_json,
            weights_uncurated,
            last_crawled_utc,
            updated_utc,
            display_name)
        VALUES (
            @slug,
            @platform,
            @profileUsername,
            @profileUrl,
            @folderWeightsJson,
            @weightsUncurated,
            @lastCrawledUtc,
            @updatedUtc,
            @displayName)
        ON CONFLICT (slug) DO UPDATE
        SET platform = EXCLUDED.platform,
            profile_username = EXCLUDED.profile_username,
            profile_url = EXCLUDED.profile_url,
            folder_weights_json = EXCLUDED.folder_weights_json,
            weights_uncurated = EXCLUDED.weights_uncurated,
            last_crawled_utc = EXCLUDED.last_crawled_utc,
            updated_utc = EXCLUDED.updated_utc,
            display_name = EXCLUDED.display_name;
        """;

    private const string SourceExistsSql = "SELECT EXISTS (SELECT 1 FROM creator_profile_source WHERE slug = @slug);";

    private const string AccountInsertSql = """
        INSERT INTO creator_profile_account (slug, platform, username, profile_url, last_crawled_utc, added_utc)
        VALUES (@Slug, @Platform, @Username, @ProfileUrl, @LastCrawledUtc, @AddedUtc)
        """;

    private const string SqliteCreateTableSql = """
        CREATE TABLE IF NOT EXISTS creator_profile_source (
            slug TEXT PRIMARY KEY,
            platform TEXT NOT NULL,
            profile_username TEXT NOT NULL,
            profile_url TEXT NULL,
            folder_weights_json TEXT NULL,
            weights_uncurated INTEGER NOT NULL DEFAULT 0,
            last_crawled_utc TEXT NULL,
            updated_utc TEXT NOT NULL DEFAULT (datetime('now')),
            display_name TEXT NULL
        );
        CREATE TABLE IF NOT EXISTS creator_profile_account (
            slug TEXT NOT NULL,
            platform TEXT NOT NULL COLLATE NOCASE,
            username TEXT NOT NULL COLLATE NOCASE,
            profile_url TEXT NULL,
            last_crawled_utc TEXT NULL,
            added_utc TEXT NOT NULL,
            PRIMARY KEY (slug, platform, username)
        );
        """;

    /// <summary>Maps persisted creator profile settings before folder weights are deserialized for harvesting.</summary>
    private sealed class CreatorProfileSourceReadModel
    {
        public required string Slug { get; init; }

        public required string Platform { get; init; }

        public required string ProfileUsername { get; init; }

        public string? ProfileUrl { get; init; }

        /// <summary>The builder's persisted display name.</summary>
        public string? DisplayName { get; init; }

        public string? FolderWeightsJson { get; init; }

        public bool WeightsUncurated { get; init; }

        public DateTimeOffset? LastCrawledUtc { get; init; }

        public DateTimeOffset UpdatedUtc { get; init; }
    }

    /// <summary>Centralizes the profile-source projection so every Dapper query maps the same columns.</summary>
    private static class CreatorProfileSourceReadColumns
    {
        public const string SelectList = "slug, platform, profile_username, profile_url, folder_weights_json, weights_uncurated, last_crawled_utc, updated_utc, display_name";
    }

    private sealed class BuilderReadModel
    {
        /// <summary>The builder's persisted slug.</summary>
        public required string Slug { get; init; }

        /// <summary>The builder's persisted display name.</summary>
        public string? DisplayName { get; init; }

        /// <summary>The persisted source update time.</summary>
        public DateTimeOffset UpdatedUtc { get; init; }
    }

    /// <summary>Restores creator profile sources from relational rows, including serialized folder weights.</summary>
    private static class CreatorProfileSourceMapper
    {
        public static CreatorProfileSource ToSource(CreatorProfileSourceReadModel row)
            => new()
            {
                Slug = row.Slug,
                Platform = row.Platform,
                ProfileUsername = row.ProfileUsername,
                ProfileUrl = row.ProfileUrl,
                DisplayName = row.DisplayName,
                FolderWeights = DeserializeFolderWeights(row.FolderWeightsJson),
                WeightsUncurated = row.WeightsUncurated,
                LastCrawledUtc = row.LastCrawledUtc,
                UpdatedUtc = row.UpdatedUtc
            };

        private static IReadOnlyDictionary<int, double> DeserializeFolderWeights(string? folderWeightsJson)
        {
            if (string.IsNullOrWhiteSpace(folderWeightsJson))
            {
                return new Dictionary<int, double>();
            }

            return JsonSerializer.Deserialize<Dictionary<int, double>>(folderWeightsJson)
                ?? new Dictionary<int, double>();
        }
    }
}
