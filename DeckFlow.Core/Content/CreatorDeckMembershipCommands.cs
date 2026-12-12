using System.Data.Common;
using Dapper;

namespace DeckFlow.Core.Content;

internal static class CreatorDeckMembershipCommands
{
    internal static Task<int> SweepOrphansAsync(
        DbConnection connection,
        DbTransaction transaction,
        string slug,
        CancellationToken cancellationToken = default)
    {
        // Why: legacy rows stay available until the primary claims them or is removed.
        return connection.ExecuteAsync(new CommandDefinition(
            """
            DELETE FROM creator_deck_cache
             WHERE creator_slug = @slug
               AND platform IS NOT NULL
               AND NOT EXISTS (
                   SELECT 1
                     FROM creator_deck_membership AS membership
                    WHERE membership.creator_slug = creator_deck_cache.creator_slug
                      AND membership.deck_id = creator_deck_cache.deck_id
               );
            """,
            new { slug },
            transaction,
            cancellationToken: cancellationToken));
    }

    internal static async Task DeleteAccountAsync(
        DbConnection connection,
        DbTransaction transaction,
        string slug,
        string platform,
        string accountUsername,
        bool wasPrimary,
        CancellationToken cancellationToken = default)
    {
        if (!await TableExistsAsync(connection, transaction, "creator_deck_cache", cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        var hasMemberships = await TableExistsAsync(connection, transaction, "creator_deck_membership", cancellationToken).ConfigureAwait(false);
        if (hasMemberships)
        {
            await DeleteUnlistedAsync(connection, transaction, slug, platform, accountUsername, [], cancellationToken).ConfigureAwait(false);
            if (wasPrimary)
            {
                await connection.ExecuteAsync(new CommandDefinition(
                    "DELETE FROM creator_deck_cache WHERE creator_slug = @slug AND platform IS NULL;",
                    new { slug },
                    transaction,
                    cancellationToken: cancellationToken)).ConfigureAwait(false);
            }

            await SweepOrphansAsync(connection, transaction, slug, cancellationToken).ConfigureAwait(false);
        }
        else if (wasPrimary)
        {
            // Why: before the cache schema upgrade, all rows belong to the legacy primary.
            await connection.ExecuteAsync(new CommandDefinition(
                "DELETE FROM creator_deck_cache WHERE creator_slug = @slug;",
                new { slug },
                transaction,
                cancellationToken: cancellationToken)).ConfigureAwait(false);
        }
    }

    internal static Task<int> DeleteUnlistedAsync(
        DbConnection connection,
        DbTransaction transaction,
        string slug,
        string platform,
        string accountUsername,
        IReadOnlyCollection<string> keepDeckIds,
        CancellationToken cancellationToken = default)
    {
        const string deleteAccountMemberships = """
            DELETE FROM creator_deck_membership
             WHERE creator_slug = @slug
               AND platform = @platform COLLATE NOCASE
               AND account_username = @accountUsername COLLATE NOCASE
            """;
        var sql = keepDeckIds.Count == 0
            ? deleteAccountMemberships
            : deleteAccountMemberships + " AND deck_id NOT IN @keepDeckIds";
        return connection.ExecuteAsync(new CommandDefinition(
            sql,
            new { slug, platform, accountUsername, keepDeckIds },
            transaction,
            cancellationToken: cancellationToken));
    }

    internal static async Task<bool> TableExistsAsync(
        DbConnection connection,
        DbTransaction transaction,
        string tableName,
        CancellationToken cancellationToken = default)
    {
        var exists = await connection.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT EXISTS (SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = @tableName);",
            new { tableName },
            transaction,
            cancellationToken: cancellationToken)).ConfigureAwait(false);
        return exists != 0;
    }
}
