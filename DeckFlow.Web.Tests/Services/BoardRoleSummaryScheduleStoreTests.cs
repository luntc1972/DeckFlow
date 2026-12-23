using System.Data.Common;
using DeckFlow.Core.Storage;
using DeckFlow.Web.Services.Harvest;
using Microsoft.Data.Sqlite;
using Xunit;

namespace DeckFlow.Web.Tests.Services;

/// <summary>Verifies the persisted nightly schedule contract with SQLite.</summary>
public sealed class BoardRoleSummaryScheduleStoreTests : IDisposable
{
    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"board-role-schedule-{Guid.NewGuid():N}.db");

    /// <summary>Verifies seeding, saves, and the database hour constraint.</summary>
    [Fact]
    public Task Schedule_PersistsOperatorSettingsAndEffectiveTime()
        => VerifyScheduleAsync(RelationalDatabaseConnection.FromSqlitePath(_databasePath));

    [Theory]
    [InlineData(-1)]
    [InlineData(24)]
    public async Task GetAsync_InvalidSeedHourThrowsOnlyWhenRowIsMissing(int hour)
    {
        var connection = RelationalDatabaseConnection.FromSqlitePath(_databasePath);
        var invalid = new BoardRoleSummaryScheduleStore(connection, new() { UtcHour = hour });

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => invalid.GetAsync());
        Assert.Contains("Harvest__BoardRoleSummary__UtcHour", error.Message);
        Assert.Contains("0-23", error.Message);

        var valid = new BoardRoleSummaryScheduleStore(connection, new() { UtcHour = 3 });
        var seed = await valid.GetAsync();
        Assert.Equal(3, seed.UtcHour);
        Assert.Equal(seed, await invalid.GetAsync());
    }

    internal static async Task VerifyScheduleAsync(RelationalDatabaseConnection connection)
    {
        var store = new BoardRoleSummaryScheduleStore(connection, new() { Enabled = true, UtcHour = 9 });
        var seed = await store.GetAsync();
        Assert.True(seed.Enabled);
        Assert.Equal(9, seed.UtcHour);
        Assert.Null(seed.EffectiveFromUtc);

        var reopened = new BoardRoleSummaryScheduleStore(connection, new() { UtcHour = 23 });
        Assert.Equal(seed, await reopened.GetAsync());

        var now = new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
        await store.SaveAsync(false, 0, now);
        Assert.Equal(new BoardRoleSummaryScheduleSnapshot(false, 0, null, now), await reopened.GetAsync());

        var enabledAt = now.AddMinutes(1);
        await reopened.SaveAsync(true, 0, enabledAt);
        Assert.Equal(new BoardRoleSummaryScheduleSnapshot(true, 0, enabledAt, enabledAt), await store.GetAsync());

        var changedAt = now.AddMinutes(2);
        await store.SaveAsync(true, 23, changedAt);
        Assert.Equal(new BoardRoleSummaryScheduleSnapshot(true, 23, changedAt, changedAt), await reopened.GetAsync());

        var savedAgainAt = now.AddMinutes(3);
        await reopened.SaveAsync(true, 23, savedAgainAt);
        var unchanged = new BoardRoleSummaryScheduleSnapshot(true, 23, changedAt, savedAgainAt);
        Assert.Equal(unchanged, await new BoardRoleSummaryScheduleStore(connection, new() { UtcHour = -1 }).GetAsync());

        await Assert.ThrowsAnyAsync<DbException>(() => store.SaveAsync(true, 24, now.AddMinutes(4)));
        await Assert.ThrowsAnyAsync<DbException>(() => store.SaveAsync(false, -1, now.AddMinutes(4)));
        Assert.Equal(unchanged, await reopened.GetAsync());
    }

    /// <summary>Removes the temporary database and clears its pool.</summary>
    public void Dispose()
    {
        using var connection = new SqliteConnection($"Data Source={_databasePath}");
        SqliteConnection.ClearPool(connection);
        File.Delete(_databasePath);
    }
}
