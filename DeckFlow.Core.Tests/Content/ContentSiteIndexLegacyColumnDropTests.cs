using DeckFlow.Core.Content;
using DeckFlow.Core.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace DeckFlow.Core.Tests;

/// <summary>Verifies that retired seed ownership is removed without losing indexed rows.</summary>
public sealed class ContentSiteIndexLegacyColumnDropTests : IDisposable
{
    private static void ClearPool(string path) => SqliteConnection.ClearPool(new SqliteConnection($"Data Source={Path.GetFullPath(path)}"));
    private readonly string _dbPath;

    public ContentSiteIndexLegacyColumnDropTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"content-site-index-seedmanaged-{Guid.NewGuid():N}.db");
    }

    public void Dispose()
    {
        if (File.Exists(_dbPath))
        {
            ClearPool(_dbPath);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            File.Delete(_dbPath);
        }
    }

    [Fact]
    public async Task EnsureSchemaAsync_LegacyTableWithSeedManagedColumn_DropsColumnAndKeepsRows()
    {
        await using (var connection = await RelationalDatabaseConnection
            .FromSqlitePath(_dbPath)
            .OpenConnectionAsync())
        {
            await using var create = connection.CreateCommand();
            create.CommandText = """
                CREATE TABLE content_site_index (
                  id                 INTEGER PRIMARY KEY AUTOINCREMENT,
                  source             TEXT NOT NULL,
                  title              TEXT NOT NULL,
                  video_url          TEXT NOT NULL,
                  artifact_path      TEXT NOT NULL,
                  published_utc      TEXT NULL,
                  pushed_to_prod_utc TEXT NULL,
                  indexed_utc        TEXT NOT NULL DEFAULT (datetime('now')),
                  archetype_tags     TEXT NOT NULL DEFAULT '[]',
                  bracket_tags       TEXT NOT NULL DEFAULT '[]',
                  card_category_tags TEXT NOT NULL DEFAULT '[]',
                  natural_key_type   TEXT NOT NULL CHECK (natural_key_type IN ('youtube_channel','podcast_rss')),
                  natural_key_value  TEXT NOT NULL,
                  is_visible         INTEGER NOT NULL DEFAULT 0,
                  is_hidden          INTEGER NOT NULL DEFAULT 0,
                  is_evergreen       INTEGER NOT NULL DEFAULT 0,
                  approval_status    TEXT NOT NULL DEFAULT 'pending',
                  body_sha256        TEXT NULL,
                  awaiting_confirm_utc TEXT NULL,
                  seed_managed       INTEGER NULL,
                  UNIQUE (natural_key_type, natural_key_value)
                );
                INSERT INTO content_site_index (source, title, video_url, artifact_path, natural_key_type, natural_key_value, approval_status, seed_managed)
                VALUES ('youtube', 'Legacy title', 'https://example.com/video', 'legacy.md', 'youtube_channel', 'legacy', 'approved', 1);
                """;
            await create.ExecuteNonQueryAsync();
        }

        var store = new ContentSiteIndexStore(_dbPath);

        await store.EnsureSchemaAsync();
        await using var conn = await RelationalDatabaseConnection
            .FromSqlitePath(_dbPath)
            .OpenConnectionAsync();
        Assert.False(await ColumnExistsAsync(conn, "seed_managed"));

        var row = Assert.Single(await store.GetAllRowsAsync());
        Assert.Equal("Legacy title", row.Title);
        Assert.Equal("legacy.md", row.ArtifactPath);
        Assert.Equal("approved", row.ApprovalStatus);

        await new ContentSiteIndexStore(_dbPath).EnsureSchemaAsync();
        Assert.False(await ColumnExistsAsync(conn, "seed_managed"));
    }

    private static async Task<bool> ColumnExistsAsync(System.Data.Common.DbConnection connection, string columnName)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA table_info(content_site_index);";
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            if (string.Equals(reader.GetString(1), columnName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
