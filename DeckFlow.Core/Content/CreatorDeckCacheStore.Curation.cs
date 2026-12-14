using System.Data.Common;
using Dapper;

namespace DeckFlow.Core.Content;

public sealed partial class CreatorDeckCacheStore
{
    /// <inheritdoc />
    public Task<IReadOnlyList<CreatorDeckSelection>> GetSelectionsAsync(string slug, CancellationToken cancellationToken = default)
    {
        return QueryCurationAsync<CreatorDeckSelection>(slug, """
            SELECT deck_id AS DeckId, platform AS Platform, included_override AS IncludedOverride,
                   auto_exclusion_reason AS AutoExclusionReason, updated_utc AS UpdatedUtc
              FROM creator_deck_selection WHERE creator_slug = @slug ORDER BY deck_id;
            """, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<bool> SetIncludedOverrideAsync(string slug, string deckId, bool? included, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(slug);
        ArgumentException.ThrowIfNullOrWhiteSpace(deckId);
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var written = await connection.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO creator_deck_selection (creator_slug, deck_id, platform, included_override, updated_utc)
            SELECT creator_slug, deck_id, platform, @included, @updatedUtc
              FROM creator_deck_cache WHERE creator_slug = @slug AND deck_id = @deckId
            ON CONFLICT (creator_slug, deck_id) DO UPDATE
               SET included_override = excluded.included_override, updated_utc = excluded.updated_utc;
            """,
            new { slug, deckId, included, updatedUtc = DateTimeOffset.UtcNow },
            cancellationToken: cancellationToken)).ConfigureAwait(false);
        return written != 0;
    }

    /// <inheritdoc />
    public async Task ReplaceAutoExclusionsAsync(
        string slug, IReadOnlyList<(string Platform, string DeckId, string Reason)> reasons, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(slug);
        ArgumentNullException.ThrowIfNull(reasons);
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var updatedUtc = DateTimeOffset.UtcNow;
        await connection.ExecuteAsync(new CommandDefinition(
            """
            UPDATE creator_deck_selection SET auto_exclusion_reason = NULL, updated_utc = @updatedUtc
             WHERE creator_slug = @slug AND auto_exclusion_reason IS NOT NULL;
            """,
            new { slug, updatedUtc }, transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);

        foreach ((string platform, string deckId, string reason) in reasons)
        {
            // Why: a measurement can outlive the cache row for its platform when raw deck IDs collide.
            await connection.ExecuteAsync(new CommandDefinition(
                """
                INSERT INTO creator_deck_selection (creator_slug, deck_id, platform, auto_exclusion_reason, updated_utc)
                SELECT creator_slug, deck_id, platform, @reason, @updatedUtc
                  FROM creator_deck_cache WHERE creator_slug = @slug AND platform = @platform AND deck_id = @deckId
                ON CONFLICT (creator_slug, deck_id) DO UPDATE
                   SET auto_exclusion_reason = excluded.auto_exclusion_reason, updated_utc = excluded.updated_utc;
                """,
                new { slug, platform = CreatorAccountNames.NormalizePlatform(platform), deckId, reason, updatedUtc },
                transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<CreatorManualDeck>> GetManualDecksAsync(string slug, CancellationToken cancellationToken = default)
    {
        return QueryCurationAsync<CreatorManualDeck>(slug, """
            SELECT deck_id AS DeckId, platform AS Platform, deck_url AS DeckUrl, added_utc AS AddedUtc
              FROM creator_manual_deck WHERE creator_slug = @slug ORDER BY deck_id;
            """, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<bool> AddManualDeckAsync(string slug, CreatorDeckCacheEntry entry, string deckUrl, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(slug);
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentException.ThrowIfNullOrWhiteSpace(entry.Platform);
        ArgumentException.ThrowIfNullOrWhiteSpace(deckUrl);
        var parameters = CreateUpsertParameters(entry with { CreatorSlug = slug }, preserveFolders: true);
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        if (!await WriteCacheRowAsync(connection, transaction, parameters, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        await connection.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO creator_manual_deck (creator_slug, deck_id, platform, deck_url, added_utc)
            VALUES (@slug, @deckId, @platform, @deckUrl, @addedUtc)
            ON CONFLICT (creator_slug, deck_id) DO UPDATE SET deck_url = excluded.deck_url;
            """,
            new { slug, deckId = entry.DeckId, platform = CreatorAccountNames.NormalizePlatform(entry.Platform), deckUrl, addedUtc = DateTimeOffset.UtcNow },
            transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <inheritdoc />
    public async Task<bool> RefreshManualDeckAsync(string slug, CreatorDeckCacheEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(slug);
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentException.ThrowIfNullOrWhiteSpace(entry.Platform);
        var parameters = CreateUpsertParameters(entry with { CreatorSlug = slug }, preserveFolders: true);
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        // Why: a late refresh must follow an owner removal without resurrecting the deck.
        var exists = await connection.ExecuteScalarAsync<int>(new CommandDefinition(
            """
            SELECT EXISTS (
                SELECT 1 FROM creator_manual_deck AS manual
                  JOIN creator_deck_cache AS cache USING (creator_slug, deck_id, platform)
                 WHERE manual.creator_slug = @creatorSlug AND manual.platform = @platform AND manual.deck_id = @deckId
            );
            """,
            new { creatorSlug = slug, platform = parameters.Get<string>("platform"), deckId = entry.DeckId },
            transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
        if (exists == 0 || !await WriteCacheRowAsync(connection, transaction, parameters, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <inheritdoc />
    public async Task<bool> RemoveManualDeckAsync(string slug, string deckId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(slug);
        ArgumentException.ThrowIfNullOrWhiteSpace(deckId);
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var parameters = new { slug, deckId };
        var removed = await connection.ExecuteAsync(new CommandDefinition(
            "DELETE FROM creator_manual_deck WHERE creator_slug = @slug AND deck_id = @deckId;",
            parameters, transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
        if (removed == 0)
        {
            return false;
        }

        await connection.ExecuteAsync(new CommandDefinition(
            "DELETE FROM creator_skipped_deck WHERE creator_slug = @slug AND deck_id = @deckId AND account_username = '';",
            parameters, transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
        await CreatorDeckCurationCommands.DeleteCacheRowsAsync(connection, transaction, """
            WHERE creator_slug = @slug AND deck_id = @deckId
              AND NOT EXISTS (
                  SELECT 1 FROM creator_deck_membership
                   WHERE creator_slug = @slug AND deck_id = @deckId
              )
            """, parameters, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <inheritdoc />
    public async Task<bool> ReplaceSkippedForAccountAsync(
        string slug, string platform, string username, IReadOnlyList<CreatorSkippedDeck> skipped, bool merge, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(slug);
        ArgumentException.ThrowIfNullOrWhiteSpace(platform);
        ArgumentNullException.ThrowIfNull(username);
        ArgumentNullException.ThrowIfNull(skipped);
        platform = CreatorAccountNames.NormalizePlatform(platform);
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        if (username.Length == 0)
        {
            var deckIds = skipped.Select(row => row.DeckId).Distinct().ToArray();
            var existingDecks = await connection.ExecuteScalarAsync<int>(new CommandDefinition(
                """
                SELECT COUNT(*) FROM creator_manual_deck
                 WHERE creator_slug = @slug AND platform = @platform AND deck_id IN @deckIds;
                """,
                new { slug, platform, deckIds }, transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
            if (existingDecks != deckIds.Length)
            {
                return false;
            }
        }
        else
        {
            var accountGuard = await GetAccountGuardAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
            if (accountGuard.Length == 0 || await connection.ExecuteScalarAsync<int>(new CommandDefinition(
                $"SELECT EXISTS (SELECT 1 WHERE 1 = 1 {accountGuard});",
                new { creatorSlug = slug, platform, accountUsername = username },
                transaction, cancellationToken: cancellationToken)).ConfigureAwait(false) == 0)
            {
                return false;
            }
        }

        if (!merge)
        {
            await connection.ExecuteAsync(new CommandDefinition(
                """
                DELETE FROM creator_skipped_deck
                 WHERE creator_slug = @slug AND platform = @platform AND account_username = @username;
                """,
                new { slug, platform, username }, transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
        }

        foreach (var row in skipped)
        {
            await connection.ExecuteAsync(new CommandDefinition(
                """
                INSERT INTO creator_skipped_deck
                    (creator_slug, platform, account_username, deck_id, deck_name, card_count, reason, seen_utc)
                VALUES (@slug, @platform, @username, @DeckId, @DeckName, @CardCount, @Reason, @SeenUtc)
                ON CONFLICT (creator_slug, platform, account_username, deck_id) DO UPDATE
                   SET deck_name = excluded.deck_name, card_count = excluded.card_count,
                       reason = excluded.reason, seen_utc = excluded.seen_utc;
                """,
                new { slug, platform, username, row.DeckId, row.DeckName, row.CardCount, row.Reason, row.SeenUtc },
                transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <inheritdoc />
    public async Task MarkValidAsync(string slug, string platform, string deckId, string? name, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(slug);
        ArgumentException.ThrowIfNullOrWhiteSpace(platform);
        ArgumentException.ThrowIfNullOrWhiteSpace(deckId);
        platform = CreatorAccountNames.NormalizePlatform(platform);
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var parameters = new { creatorSlug = slug, platform, deckId, name };

        var hasAccounts = await CreatorDeckMembershipCommands.TableExistsAsync(
            connection, transaction, "creator_profile_account", cancellationToken).ConfigureAwait(false);
        var liveAccountJoin = hasAccounts
            ? """
              JOIN creator_profile_account AS account
                ON account.slug = membership.creator_slug
               AND account.platform = membership.platform COLLATE NOCASE
               AND account.username = membership.account_username COLLATE NOCASE
              """
            : string.Empty;

        // Why: an equal-hash hit must be attributed to a live account or still be manual before it can clear a skip.
        var canMarkValid = await connection.ExecuteScalarAsync<int>(new CommandDefinition(
            $$"""
            SELECT EXISTS (
                SELECT 1 FROM creator_deck_cache AS cache
                 WHERE creator_slug = @creatorSlug AND platform = @platform AND deck_id = @deckId
                   AND (
                       EXISTS (SELECT 1 FROM creator_manual_deck WHERE creator_slug = @creatorSlug AND platform = @platform AND deck_id = @deckId)
                       OR EXISTS (
                           SELECT 1 FROM creator_deck_membership AS membership
                           {{liveAccountJoin}}
                            WHERE membership.creator_slug = @creatorSlug AND membership.platform = @platform AND membership.deck_id = @deckId
                       )
                   )
            );
            """,
            parameters, transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
        if (canMarkValid == 0)
        {
            return;
        }

        await connection.ExecuteAsync(new CommandDefinition(
            """
            UPDATE creator_deck_cache SET deck_name = @name
             WHERE creator_slug = @creatorSlug AND platform = @platform AND deck_id = @deckId
               AND @name IS NOT NULL AND deck_name IS NOT @name;
            """,
            parameters, transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
        await ClearDeckSkipsAsync(connection, transaction, parameters, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<CreatorSkippedDeck>> GetSkippedAsync(string slug, CancellationToken cancellationToken = default)
    {
        return QueryCurationAsync<CreatorSkippedDeck>(slug, """
            SELECT deck_id AS DeckId, platform AS Platform, account_username AS AccountUsername,
                   deck_name AS DeckName, card_count AS CardCount, reason AS Reason, seen_utc AS SeenUtc
              FROM (
                  SELECT *, ROW_NUMBER() OVER (PARTITION BY platform, deck_id ORDER BY seen_utc DESC, account_username) AS observation_rank
                    FROM creator_skipped_deck WHERE creator_slug = @slug
              )
             WHERE observation_rank = 1 ORDER BY platform, deck_id;
            """, cancellationToken);
    }

    /// <inheritdoc />
    public async Task ReplaceDeckMetricsAsync(string slug, IReadOnlyList<CreatorDeckMetricValue> values, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(slug);
        ArgumentNullException.ThrowIfNull(values);
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await connection.ExecuteAsync(new CommandDefinition(
            "DELETE FROM creator_deck_metric WHERE creator_slug = @slug;",
            new { slug }, transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
        foreach (var row in values)
        {
            await connection.ExecuteAsync(new CommandDefinition(
                """
                INSERT INTO creator_deck_metric (creator_slug, deck_id, metric, value, measured_utc)
                SELECT creator_slug, deck_id, @Metric, @Value, @MeasuredUtc
                  FROM creator_deck_cache WHERE creator_slug = @slug AND platform = @platform AND deck_id = @DeckId
                ON CONFLICT (creator_slug, deck_id, metric) DO UPDATE
                   SET value = excluded.value, measured_utc = excluded.measured_utc;
                """,
                new { slug, platform = CreatorAccountNames.NormalizePlatform(row.Platform), row.DeckId, row.Metric, row.Value, row.MeasuredUtc },
                transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<CreatorDeckMetricValue>> GetDeckMetricsAsync(string slug, CancellationToken cancellationToken = default)
    {
        return QueryCurationAsync<CreatorDeckMetricValue>(slug, """
            SELECT measured.deck_id AS DeckId, cache.platform AS Platform, measured.metric AS Metric,
                   measured.value AS Value, measured.measured_utc AS MeasuredUtc
              FROM creator_deck_metric AS measured
              JOIN creator_deck_cache AS cache USING (creator_slug, deck_id)
             WHERE measured.creator_slug = @slug ORDER BY measured.deck_id, measured.metric;
            """, cancellationToken);
    }

    private async Task<IReadOnlyList<T>> QueryCurationAsync<T>(string slug, string sql, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(slug);
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await connection.QueryAsync<T>(new CommandDefinition(sql, new { slug }, cancellationToken: cancellationToken)).ConfigureAwait(false);
        return rows.ToArray();
    }

    private static async Task<bool> WriteCacheRowAsync(
        DbConnection connection, DbTransaction transaction, DynamicParameters parameters, CancellationToken cancellationToken)
    {
        var written = await connection.ExecuteAsync(new CommandDefinition(
            UpsertSql, parameters, transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
        if (written == 0)
        {
            return false;
        }

        await ClearDeckSkipsAsync(connection, transaction, new
        {
            creatorSlug = parameters.Get<string>("creatorSlug"),
            deckId = parameters.Get<string>("deckId")
        }, cancellationToken).ConfigureAwait(false);
        return true;
    }

    private static Task<int> ClearDeckSkipsAsync(
        DbConnection connection, DbTransaction transaction, object parameters, CancellationToken cancellationToken)
    {
        // Why: a legacy writer can refresh a platform-bearing row while supplying a null platform.
        return connection.ExecuteAsync(new CommandDefinition(
            """
            DELETE FROM creator_skipped_deck
             WHERE creator_slug = @creatorSlug AND deck_id = @deckId
               AND platform = (SELECT platform FROM creator_deck_cache WHERE creator_slug = @creatorSlug AND deck_id = @deckId);
            """,
            parameters, transaction, cancellationToken: cancellationToken));
    }

    private const string SqliteCreateCurationTablesSql = """
        CREATE TABLE IF NOT EXISTS creator_deck_selection (
            creator_slug TEXT NOT NULL,
            deck_id TEXT NOT NULL,
            platform TEXT NULL,
            included_override INTEGER NULL,
            auto_exclusion_reason TEXT NULL,
            updated_utc TEXT NOT NULL,
            PRIMARY KEY (creator_slug, deck_id)
        );
        CREATE TABLE IF NOT EXISTS creator_manual_deck (
            creator_slug TEXT NOT NULL,
            deck_id TEXT NOT NULL,
            platform TEXT NOT NULL,
            deck_url TEXT NOT NULL,
            added_utc TEXT NOT NULL,
            PRIMARY KEY (creator_slug, deck_id)
        );
        CREATE TABLE IF NOT EXISTS creator_skipped_deck (
            creator_slug TEXT NOT NULL,
            platform TEXT NOT NULL COLLATE NOCASE,
            account_username TEXT NOT NULL COLLATE NOCASE,
            deck_id TEXT NOT NULL,
            deck_name TEXT NULL,
            card_count INTEGER NOT NULL,
            reason TEXT NOT NULL,
            seen_utc TEXT NOT NULL,
            PRIMARY KEY (creator_slug, platform, account_username, deck_id)
        );
        CREATE TABLE IF NOT EXISTS creator_deck_metric (
            creator_slug TEXT NOT NULL,
            deck_id TEXT NOT NULL,
            metric TEXT NOT NULL,
            value REAL NOT NULL,
            measured_utc TEXT NOT NULL,
            PRIMARY KEY (creator_slug, deck_id, metric)
        );
        """;
}
