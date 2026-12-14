using DeckFlow.Core.Content;
using Microsoft.Data.Sqlite;

namespace DeckFlow.Studio.Tests;

internal sealed class CreatorDeckTestDatabase : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory();
    private readonly string _databasePath;

    internal CreatorDeckTestDatabase()
    {
        _databasePath = Path.Combine(_directory.FullName, "creator-decks.sqlite");
        Cache = new CreatorDeckCacheStore(_databasePath);
        Sources = new CreatorProfileSourceStore(_databasePath);
    }

    internal CreatorDeckCacheStore Cache { get; }
    internal CreatorProfileSourceStore Sources { get; }

    /// <inheritdoc />
    public void Dispose()
    {
        // Why: A pooled SQLite connection can keep the test database locked on Windows.
        using var connection = new SqliteConnection($"Data Source={_databasePath}");
        SqliteConnection.ClearPool(connection);
        _directory.Delete(recursive: true);
    }
}
