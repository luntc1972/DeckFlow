using DeckFlow.Core.Storage;
using DeckFlow.Web.Tests.Services;
using Xunit;

namespace DeckFlow.Web.Tests.Integration;

/// <summary>Verifies the persisted nightly schedule contract with PostgreSQL.</summary>
public sealed class BoardRoleSummarySchedulePostgresTests : IClassFixture<PostgresContainerFixture>
{
    private readonly PostgresContainerFixture _fixture;

    /// <summary>Uses the integration suite's PostgreSQL container.</summary>
    public BoardRoleSummarySchedulePostgresTests(PostgresContainerFixture fixture) => _fixture = fixture;

    /// <summary>Verifies seeding, saves, and the database hour constraint.</summary>
    [PostgresFact]
    public async Task Schedule_PersistsOperatorSettingsAndEffectiveTime()
    {
        var connectionString = await _fixture.GetConnectionStringOrSkipAsync();
        var connection = new RelationalDatabaseConnection(RelationalDatabaseProvider.Postgres, connectionString);
        await BoardRoleSummaryScheduleStoreTests.VerifyScheduleAsync(connection);
    }
}
