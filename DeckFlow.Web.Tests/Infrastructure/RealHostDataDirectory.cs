using Microsoft.Data.Sqlite;

namespace DeckFlow.Web.Tests.Infrastructure;

/// <summary>Isolates persisted state for a real-host test in the AdminEnvSerial collection.</summary>
internal sealed class RealHostDataDirectory : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"deckflow-real-host-{Guid.NewGuid():N}");
    private readonly EnvScope _scope;
    private readonly EnvScope _providerScope;
    private readonly EnvScope _connectionScope;

    public RealHostDataDirectory()
    {
        Directory.CreateDirectory(_directory);
        // Why: inherited database settings must not route isolated tests to PostgreSQL.
        _providerScope = EnvScope.Clear("DECKFLOW_DATABASE_PROVIDER");
        _connectionScope = EnvScope.Clear("DECKFLOW_DATABASE_CONNECTION_STRING");
        _scope = EnvScope.Set("MTG_DATA_DIR", _directory);
    }

    public void Dispose()
    {
        _scope.Dispose();
        _connectionScope.Dispose();
        _providerScope.Dispose();
        SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
            // Why: Windows may retain SQLite handles briefly after the host is disposed.
        }
        catch (UnauthorizedAccessException)
        {
            // Why: cleanup is best effort when Windows retains a file handle.
        }
    }
}
