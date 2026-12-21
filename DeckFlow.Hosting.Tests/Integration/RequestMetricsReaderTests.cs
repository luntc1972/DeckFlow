using DeckFlow.Core.Storage;
using DeckFlow.Hosting.Analytics;
using DeckFlow.Web.Services.Analytics;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DeckFlow.Web.Tests.Integration;

public sealed class RequestMetricsReaderTests : IClassFixture<PostgresContainerFixture>
{
    private static readonly TimeSpan MidnightMargin = TimeSpan.FromMinutes(1);
    private readonly PostgresContainerFixture _fixture;

    public RequestMetricsReaderTests(PostgresContainerFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task Reader_SqliteWithoutDatabaseFile_ReturnsEmptyRowsAndStableRevision()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"request-metrics-reader-{Guid.NewGuid():N}");
        var databasePath = Path.Combine(directory, "missing.db");
        var resolutions = 0;
        var reader = new RequestMetricsReader(
            () =>
            {
                resolutions++;
                return RelationalDatabaseConnection.FromSqlitePath(databasePath);
            },
            NullLogger.Instance);

        var revision = await reader.GetMetricsRevisionAsync();
        var rows = await reader.LoadRowsAsync("7d");

        Assert.Equal("|0", revision);
        Assert.Empty(rows);
        Assert.Equal(2, resolutions);
        Assert.False(File.Exists(databasePath));
        Assert.False(Directory.Exists(directory));
    }

    [PostgresFact]
    public async Task Reader_RowsWrittenByStore_AggregatesRangesRevisionAndSparkline()
    {
        var connectionString = await _fixture.GetConnectionStringOrSkipAsync();
        var connection = new RelationalDatabaseConnection(RelationalDatabaseProvider.Postgres, connectionString);
        var store = new RequestMetricsStore(connection);
        await store.EnsureSchemaAsync();
        var reader = new RequestMetricsReader(() => connection, NullLogger.Instance);

        Assert.Equal("|0", await reader.GetMetricsRevisionAsync());

        // Why: the reader compares against the database date and UTC now, so stay clear of midnight.
        var today = await StableUtcTodayAsync();
        var suffix = Guid.NewGuid().ToString("N");
        var routeA = $"Test{suffix}/A";
        var routeB = $"Test{suffix}/B";
        await store.UpsertBatchAsync(
        [
            new RequestMetricEvent(routeA, today, 200, false, "dummy-ip-1"),
            new RequestMetricEvent(routeA, today, 200, false, "dummy-ip-1"),
            new RequestMetricEvent(routeA, today, 500, true, "dummy-ip-2"),
            new RequestMetricEvent(routeA, today.AddDays(-3), 200, false, "dummy-ip-3"),
            new RequestMetricEvent(routeA, today.AddDays(-3), 200, false, "dummy-ip-3"),
            new RequestMetricEvent(routeA, today.AddDays(-20), 200, false, "dummy-ip-4"),
            new RequestMetricEvent(routeB, today, 200, false, "dummy-ip-1"),
        ]);

        var todayRows = Find(await reader.LoadRowsAsync("today"), routeA);
        Assert.Equal(3, todayRows.Hits);
        Assert.Equal(2, todayRows.UniqueIps);

        var weekRows = await reader.LoadRowsAsync("7d");
        var weekA = Find(weekRows, routeA);
        Assert.Equal(5, weekA.Hits);
        Assert.Equal(3, weekA.UniqueIps);
        Assert.Equal(0.2, weekA.ErrorRate, 6);
        Assert.Equal(14, weekA.HitsByDay.Count);
        Assert.Equal(3, weekA.HitsByDay[13]);
        Assert.Equal(2, weekA.HitsByDay[10]);
        Assert.Equal(5, weekA.HitsByDay.Sum());
        Assert.Equal(1, Find(weekRows, routeB).Hits);
        Assert.True(weekRows.Select(r => r.RouteKey).Distinct(StringComparer.Ordinal).Count() == weekRows.Count);

        var monthA = Find(await reader.LoadRowsAsync("30d"), routeA);
        Assert.Equal(6, monthA.Hits);
        Assert.Equal(4, monthA.UniqueIps);
        Assert.Equal(5, monthA.HitsByDay.Sum());

        var allA = Find(await reader.LoadRowsAsync("all"), routeA);
        Assert.Equal(6, allA.Hits);
        Assert.Equal(4, allA.UniqueIps);

        Assert.Equal($"{today:yyyy-MM-dd}|7", await reader.GetMetricsRevisionAsync());
    }

    private static RequestMetricsRouteRow Find(IReadOnlyList<RequestMetricsRouteRow> rows, string routeKey)
        => Assert.Single(rows, r => r.RouteKey == routeKey);

    private static async Task<DateOnly> StableUtcTodayAsync()
    {
        var timeOfDay = DateTime.UtcNow.TimeOfDay;
        if (timeOfDay > TimeSpan.FromHours(24) - MidnightMargin)
        {
            await Task.Delay(MidnightMargin + MidnightMargin);
        }
        else if (timeOfDay < MidnightMargin)
        {
            await Task.Delay(MidnightMargin);
        }

        return DateOnly.FromDateTime(DateTime.UtcNow);
    }
}
