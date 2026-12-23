using Dapper;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Models;
using DeckFlow.Core.Storage;
using Npgsql;
using Xunit;

namespace DeckFlow.Web.Tests.Integration;

/// <summary>Exercises the repair update against a concurrent PostgreSQL queue writer.</summary>
public sealed class CardIdentityCollisionRepairPostgresTests(PostgresContainerFixture fixture)
    : IClassFixture<PostgresContainerFixture>
{
    /// <summary>A queue row changed by another writer after selection is left alone by the update.</summary>
    [PostgresFact]
    public async Task RequeueAsync_ConcurrentPendingTransition_PreservesQueueRow()
    {
        var testConnection = await fixture.GetConnectionStringOrSkipAsync();
        var schema = $"identity_repair_race_{Guid.NewGuid():N}";
        await using var writer = new NpgsqlConnection(testConnection);
        await writer.OpenAsync();
        await writer.ExecuteAsync($"CREATE SCHEMA {schema};");
        try
        {
            var builder = new NpgsqlConnectionStringBuilder(testConnection) { SearchPath = schema, Pooling = false };
            var target = new RelationalDatabaseConnection(RelationalDatabaseProvider.Postgres, builder.ConnectionString);
            var repository = new CategoryKnowledgeRepository(target);
            await repository.EnsureSchemaAsync();

            const string deckId = "concurrent-repair";
            await repository.AddDeckIdsAsync([deckId]);
            await DeckCategoryCacheWriter.ReplaceDeckEntriesAsync(repository, $"archidekt_live:{deckId}",
                [new DeckEntry { Name = "Goblin", NormalizedName = "goblin", Category = "Ramp", Board = "maybeboard", Quantity = 1 }]);
            await repository.MarkDeckProcessedAsync(deckId, "Test Commander");

            var repair = new CardIdentityCollisionRepair(isPostgres: true);
            await using var connection = await target.OpenConnectionAsync();
            await using var transaction = await connection.BeginTransactionAsync();
            var selected = await repair.SelectCohortAsync(connection, transaction, default);
            var id = Assert.Single(selected).DeckQueueId;
            await writer.ExecuteAsync(
                $"""
                UPDATE {schema}.deck_queue SET processed = 0, transient_failure_count = 2, content_hash = 'untouched',
                    refresh_requested_utc = '2025-01-01T00:00:00Z' WHERE id = @id;
                """, new { id });

            var updated = await repair.RequeueAsync(connection, transaction, selected, DateTime.UtcNow, default);
            await transaction.CommitAsync();

            Assert.Empty(updated);
            var row = await connection.QuerySingleAsync<(int Processed, int Skipped, int Failures, string Hash, string Refresh)>(
                "SELECT processed, skipped, transient_failure_count, content_hash, refresh_requested_utc FROM deck_queue WHERE id = @id;",
                new { id });
            Assert.Equal((0, 0, 2, "untouched", "2025-01-01T00:00:00Z"), row);
        }
        finally
        {
            await writer.ExecuteAsync($"DROP SCHEMA {schema} CASCADE;");
        }
    }
}
