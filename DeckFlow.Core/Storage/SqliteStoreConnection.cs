namespace DeckFlow.Core.Storage;

internal static class SqliteStoreConnection
{
    internal static RelationalDatabaseConnection Create(string databasePath)
    {
        var connection = RelationalDatabaseConnection.FromSqlitePath(databasePath);
        var directory = Path.GetDirectoryName(connection.ExtractSqlitePath());
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        return connection;
    }
}
