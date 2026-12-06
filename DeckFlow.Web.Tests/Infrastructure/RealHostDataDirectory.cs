using Microsoft.Data.Sqlite;

namespace DeckFlow.Web.Tests.Infrastructure;

/// <summary>Isolates persisted state for a real-host test in the AdminEnvSerial collection.</summary>
internal sealed class RealHostDataDirectory : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"deckflow-real-host-{Guid.NewGuid():N}");
    private readonly EnvScope _scope;

    public RealHostDataDirectory()
    {
        Directory.CreateDirectory(_directory);
        _scope = EnvScope.Set("MTG_DATA_DIR", _directory);
    }

    public void Dispose()
    {
        _scope.Dispose();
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
