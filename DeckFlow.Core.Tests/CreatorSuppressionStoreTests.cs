using System.IO;
using DeckFlow.Core.Content;
using DeckFlow.Core.Storage;
using Microsoft.Data.Sqlite;
using Npgsql;
using Xunit;

namespace DeckFlow.Core.Tests;

public sealed class CreatorSuppressionStoreTests : IDisposable
{
    private static void ClearPool(string path) => SqliteConnection.ClearPool(new SqliteConnection($"Data Source={Path.GetFullPath(path)}"));
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"creator-suppression-{Guid.NewGuid():N}.db");

    public void Dispose()
    {
        ClearPool(_dbPath);
        if (File.Exists(_dbPath)) File.Delete(_dbPath);
    }

    [Fact]
    public async Task SuppressAsync_RoundTripsStoredEntry()
    {
        var store = CreateStore();
        await store.SuppressAsync("bramble-hollow", new[] { "Bramble Hollow", "bramblehollow" }, "request", DateTimeOffset.UtcNow, "note");

        var entry = Assert.Single(await store.ListAsync());
        Assert.Equal("bramble-hollow", entry.Slug);
        Assert.Equal("request", entry.Reason);
    }

    [Fact]
    public async Task SuppressAsync_RetainsMatcherDistinctLookalikeAliases()
    {
        var store = CreateStore();
        await store.SuppressAsync("one", new[] { "\u00B5x", "\u03BCx" }, "request", DateTimeOffset.UtcNow, null);
        Assert.Equal(new[] { "\u00B5x", "\u03BCx" }, Assert.Single(await store.ListAsync()).Aliases);
    }

    [Fact]
    public async Task SuppressAsync_CollapsesAliasesEquivalentUnderBothComparers()
    {
        var store = CreateStore();
        await store.SuppressAsync("one", new[] { "Elk", "elk" }, "request", DateTimeOffset.UtcNow, null);
        Assert.Equal(new[] { "Elk" }, Assert.Single(await store.ListAsync()).Aliases);
    }

    [Fact]
    public async Task SuppressAsync_AllowsMatcherDistinctAliasesOnDifferentCreators()
    {
        var store = CreateStore();
        await store.SuppressAsync("one", new[] { "\u00B5x" }, "request", DateTimeOffset.UtcNow, null);
        await store.SuppressAsync("two", new[] { "\u03BCx" }, "request", DateTimeOffset.UtcNow, null);
        Assert.Equal(2, (await store.ListAsync()).Count);
    }

    [Fact]
    public async Task SuppressAsync_AfterLookalikeAliases_AllowsFurtherWrites()
    {
        var store = CreateStore();
        await store.SuppressAsync("one", new[] { "\u00B5x", "\u03BCx" }, "request", DateTimeOffset.UtcNow, null);
        await store.SuppressAsync("two", Array.Empty<string>(), "request", DateTimeOffset.UtcNow, null);
        await store.SuppressAsync("two", new[] { "Other" }, "request", DateTimeOffset.UtcNow, null);
        Assert.Equal(2, (await store.ListAsync()).Count);
    }

    [Fact]
    public async Task SuppressAsync_AllowsOwnSlugRepeatedAsAlias()
    {
        var store = CreateStore();
        await store.SuppressAsync("elk", new[] { "Elk" }, "request", DateTimeOffset.UtcNow, null);
        await store.SuppressAsync("other", Array.Empty<string>(), "request", DateTimeOffset.UtcNow, null);
        Assert.Equal(2, (await store.ListAsync()).Count);
    }

    [Fact]
    public async Task MatcherFromList_AliasResolvesToCanonicalSlug()
    {
        var store = CreateStore();
        await store.SuppressAsync("bramble-hollow", new[] { "Bramble Hollow" }, "request", DateTimeOffset.UtcNow, null);

        Assert.True(new CreatorSuppressionMatcher(await store.ListAsync()).IsSuppressed("Bramble Hollow"));
    }

    [Fact]
    public async Task SuppressAsync_UsesSqliteProvider()
    {
        var store = CreateStore();
        await store.SuppressAsync("sqlite", Array.Empty<string>(), "request", DateTimeOffset.UtcNow, null);
        Assert.True(new CreatorSuppressionMatcher(await store.ListAsync()).IsSuppressed("sqlite"));
    }

    [Fact]
    public async Task SuppressAsync_UsesPostgresProvider()
    {
        var sql = CreatorSuppressionStore.GetSql(RelationalDatabaseProvider.Postgres);

        Assert.Contains("creator_suppression", sql.Schema);
        Assert.Contains("creator_suppression_state", sql.Schema);
        Assert.Contains("revision BIGINT", sql.Schema, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ON CONFLICT", sql.Upsert, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("revision = revision + 1", sql.Increment, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(sql.Increment, CreatorSuppressionStore.GetSql(RelationalDatabaseProvider.Postgres).Increment);
    }

    [CreatorSuppressionPostgresFact]
    public async Task SuppressAsync_UsesPostgresProviderLive()
    {
        var slug = $"postgres-{Guid.NewGuid():N}";
        var store = new CreatorSuppressionStore(new RelationalDatabaseConnection(RelationalDatabaseProvider.Postgres, Environment.GetEnvironmentVariable("DECKFLOW_TEST_POSTGRES")!));
        try
        {
            await store.SuppressAsync(slug, Array.Empty<string>(), "request", DateTimeOffset.UtcNow, null);
            Assert.True(new CreatorSuppressionMatcher(await store.ListAsync()).IsSuppressed(slug));
        }
        finally { await store.UnsuppressAsync(slug); }
    }

    [Fact]
    public async Task SuppressAsync_MarksCreatorSuppressed()
    {
        var store = CreateStore();
        await store.SuppressAsync("creator", Array.Empty<string>(), "request", DateTimeOffset.UtcNow, null);
        Assert.True(new CreatorSuppressionMatcher(await store.ListAsync()).IsSuppressed("creator"));
    }

    [Fact]
    public async Task UnsuppressAsync_RemovesCreator()
    {
        var store = CreateStore();
        await store.SuppressAsync("creator", Array.Empty<string>(), "request", DateTimeOffset.UtcNow, null);
        await store.UnsuppressAsync("creator");
        Assert.False(new CreatorSuppressionMatcher(await store.ListAsync()).IsSuppressed("creator"));
    }

    [Fact]
    public async Task MatcherFromList_UnreadableTableThrows()
    {
        var store = CreateStore();
        await store.EnsureSchemaAsync();
        await using (var connection = new SqliteConnection($"Data Source={Path.GetFullPath(_dbPath)}"))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "DROP TABLE creator_suppression;";
            await command.ExecuteNonQueryAsync();
        }
        await Assert.ThrowsAnyAsync<Exception>(async () => { _ = new CreatorSuppressionMatcher(await store.ListAsync()).IsSuppressed("creator"); });
    }

    [Fact]
    public async Task SuppressAsync_BumpsRevisionInSameTransaction()
    {
        var store = CreateStore();
        var before = await store.GetRevisionAsync();
        await store.SuppressAsync("creator", Array.Empty<string>(), "request", DateTimeOffset.UtcNow, null);
        Assert.Equal(before + 1, await store.GetRevisionAsync());
    }

    [Fact]
    public async Task SuppressAsync_RefusesAliasConflict()
    {
        var store = CreateStore();
        await store.SuppressAsync("one", new[] { "shared" }, "request", DateTimeOffset.UtcNow, null);
        await Assert.ThrowsAsync<CreatorAliasConflictException>(() => store.SuppressAsync("two", new[] { "shared" }, "request", DateTimeOffset.UtcNow, null));
    }

    [Fact]
    public async Task SuppressAsync_RefusesCaseVariantAliasConflict()
    {
        var store = CreateStore();
        await store.SuppressAsync("one", new[] { "Elk" }, "request", DateTimeOffset.UtcNow, null);
        await Assert.ThrowsAsync<CreatorAliasConflictException>(() => store.SuppressAsync("two", new[] { "ELK" }, "request", DateTimeOffset.UtcNow, null));
    }

    private CreatorSuppressionStore CreateStore() => new(RelationalDatabaseConnection.FromSqlitePath(_dbPath));
}
