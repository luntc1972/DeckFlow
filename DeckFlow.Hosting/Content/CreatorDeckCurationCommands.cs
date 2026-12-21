using System.Data.Common;
using Dapper;

namespace DeckFlow.Core.Content;

internal static class CreatorDeckCurationCommands
{
    private static readonly string[] CacheDependentTables = ["creator_deck_selection", "creator_deck_metric"];
    private static readonly string[] CurationTables = [.. CacheDependentTables, "creator_manual_deck", "creator_skipped_deck"];

    internal static async Task<string> GetManualExemptionAsync(
        DbConnection connection, DbTransaction transaction, CancellationToken cancellationToken)
    {
        return await CreatorDeckMembershipCommands.TableExistsAsync(
            connection, transaction, "creator_manual_deck", cancellationToken).ConfigureAwait(false)
            ? """
               AND NOT EXISTS (
                   SELECT 1 FROM creator_manual_deck AS manual
                    WHERE manual.creator_slug = target.creator_slug
                      AND manual.deck_id = target.deck_id
               )
              """
            : string.Empty;
    }

    internal static async Task<int> DeleteCacheRowsAsync(
        DbConnection connection, DbTransaction transaction, string predicate, object parameters, CancellationToken cancellationToken)
    {
        // Why: use the same cache predicate for dependent rows and the delete count, including legacy rows.
        foreach (var table in CacheDependentTables)
        {
            if (await CreatorDeckMembershipCommands.TableExistsAsync(connection, transaction, table, cancellationToken).ConfigureAwait(false))
            {
                await connection.ExecuteAsync(new CommandDefinition(
                    $"""
                    DELETE FROM {table}
                     WHERE (creator_slug, deck_id) IN (
                         SELECT target.creator_slug, target.deck_id FROM creator_deck_cache AS target {predicate}
                     );
                    """,
                    parameters, transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
            }
        }

        return await connection.ExecuteAsync(new CommandDefinition(
            $"DELETE FROM creator_deck_cache AS target {predicate};",
            parameters, transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    internal static async Task DeleteForCreatorAsync(
        DbConnection connection, DbTransaction transaction, string predicate, object parameters, CancellationToken cancellationToken)
    {
        foreach (var table in CurationTables)
        {
            if (await CreatorDeckMembershipCommands.TableExistsAsync(connection, transaction, table, cancellationToken).ConfigureAwait(false))
            {
                await connection.ExecuteAsync(new CommandDefinition(
                    $"DELETE FROM {table} {predicate};",
                    parameters, transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
            }
        }
    }

    internal static async Task DeleteAccountSkipsAsync(
        DbConnection connection, DbTransaction transaction, string slug, string platform, string accountUsername, CancellationToken cancellationToken)
    {
        if (await CreatorDeckMembershipCommands.TableExistsAsync(
            connection, transaction, "creator_skipped_deck", cancellationToken).ConfigureAwait(false))
        {
            await connection.ExecuteAsync(new CommandDefinition(
                """
                DELETE FROM creator_skipped_deck
                 WHERE creator_slug = @slug AND platform = @platform AND account_username = @accountUsername;
                """,
                new { slug, platform, accountUsername }, transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
        }
    }
}
