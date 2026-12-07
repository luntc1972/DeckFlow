using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Storage;
using Npgsql;

namespace DeckFlow.Core.Tests.Knowledge;

/// <summary>Runs commander aggregate parity checks against PostgreSQL.</summary>
public sealed class CommanderCategoryAggregatePostgresTests
{
    [CreatorSuppressionPostgresFact]
    public Task CanonicalSpellingsAndBlank_MatchesMembershipReduction()
        => WithRepositoryAsync(CategoryKnowledgeRepositoryTests.VerifyCanonicalSpellingsAndBlankAsync);

    [CreatorSuppressionPostgresFact]
    public Task WithMaxRows_EqualsFilteredPrefixOfUnbounded()
        => WithRepositoryAsync(repository => CategoryKnowledgeRepositoryTests.VerifyFilteredPrefixAsync(repository, 1));

    [CreatorSuppressionPostgresFact]
    public Task FewerEligibleThanCap_ReturnsAllEligible()
        => WithRepositoryAsync(repository => CategoryKnowledgeRepositoryTests.VerifyFilteredPrefixAsync(repository, 10));

    [CreatorSuppressionPostgresFact]
    public Task GenericDroppedWhenSpecificPresent_MatchesMembershipReduction()
        => WithRepositoryAsync(CategoryKnowledgeRepositoryTests.VerifyGenericDroppedAsync);

    [CreatorSuppressionPostgresFact]
    public Task ManyDecks_MatchesMembershipReduction()
        => WithRepositoryAsync(CategoryKnowledgeRepositoryTests.VerifyManyDecksAsync);

    private static async Task WithRepositoryAsync(Func<CategoryKnowledgeRepository, Task> verify)
    {
        var schema = $"commander_aggregate_test_{Guid.NewGuid():N}";
        var connectionString = Environment.GetEnvironmentVariable("DECKFLOW_TEST_POSTGRES")!;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using (var createSchema = new NpgsqlCommand($"CREATE SCHEMA {schema};", connection))
        {
            await createSchema.ExecuteNonQueryAsync();
        }

        try
        {
            var testConnectionString = new NpgsqlConnectionStringBuilder(connectionString) { SearchPath = schema }.ConnectionString;
            var repository = new CategoryKnowledgeRepository(new RelationalDatabaseConnection(RelationalDatabaseProvider.Postgres, testConnectionString));
            await repository.EnsureSchemaAsync();
            await verify(repository);
        }
        finally
        {
            await using var dropSchema = new NpgsqlCommand($"DROP SCHEMA IF EXISTS {schema} CASCADE;", connection);
            await dropSchema.ExecuteNonQueryAsync();
        }
    }
}
