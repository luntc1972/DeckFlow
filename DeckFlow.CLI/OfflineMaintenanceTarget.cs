using System.Data.Common;
using DeckFlow.Core.Storage;
using Microsoft.Data.Sqlite;
using Npgsql;

namespace DeckFlow.CLI;

internal static class OfflineMaintenanceTarget
{
    internal const string ConnectionStringVariable = "DECKFLOW_DATABASE_CONNECTION_STRING";
    private const string ProviderVariable = "DECKFLOW_DATABASE_PROVIDER";

    internal static RelationalDatabaseConnection? Resolve(
        FileInfo? sqliteFile, string? postgresOption, Func<string, string?> readEnvironment,
        TextWriter output, TextWriter error, SqliteOpenMode sqliteMode = SqliteOpenMode.ReadWrite)
    {
        var environmentConnectionString = readEnvironment(ConnectionStringVariable);
        var hasEnvironment = !string.IsNullOrWhiteSpace(environmentConnectionString);
        if (hasEnvironment && postgresOption is not null)
        {
            return TargetError(error, $"--connection-string cannot be combined with {ConnectionStringVariable}.");
        }

        var postgresConnectionString = hasEnvironment ? environmentConnectionString : postgresOption;
        if (sqliteFile is not null && !string.IsNullOrWhiteSpace(postgresConnectionString))
        {
            return TargetError(error, $"--db cannot be combined with --connection-string or {ConnectionStringVariable}.");
        }

        if (sqliteFile is null && string.IsNullOrWhiteSpace(postgresConnectionString))
        {
            return TargetError(error, $"Specify --db, --connection-string, or {ConnectionStringVariable}.");
        }

        var providerText = readEnvironment(ProviderVariable);
        if (hasEnvironment && (!Enum.TryParse<RelationalDatabaseProvider>(providerText, ignoreCase: true, out var provider)
            || provider != RelationalDatabaseProvider.Postgres))
        {
            return TargetError(error, $"Set {ProviderVariable}=Postgres to use {ConnectionStringVariable} for this command.");
        }

        RelationalDatabaseConnection target;
        if (sqliteFile is not null)
        {
            target = new RelationalDatabaseConnection(RelationalDatabaseProvider.Sqlite,
                new SqliteConnectionStringBuilder
                {
                    DataSource = sqliteFile.FullName,
                    Mode = sqliteMode,
                    Pooling = false
                }.ConnectionString);
            output.WriteLine($"Target: SQLite, database={sqliteFile.FullName}.");
        }
        else
        {
            NpgsqlConnectionStringBuilder builder;
            try
            {
                builder = new NpgsqlConnectionStringBuilder(PostgresConnectionStringNormalizer.Normalize(postgresConnectionString!));
            }
            catch (Exception ex) when (ex is ArgumentException or FormatException or InvalidOperationException)
            {
                return TargetError(error, "Invalid Postgres connection string.");
            }

            if (string.IsNullOrWhiteSpace(builder.Host))
            {
                return TargetError(error, "The Postgres connection string must specify a host.");
            }

            if (string.IsNullOrEmpty(builder.Database))
            {
                builder.Database = builder.Username ?? readEnvironment("PGUSER") ?? Environment.UserName;
            }

            target = new RelationalDatabaseConnection(RelationalDatabaseProvider.Postgres, builder.ConnectionString);
            output.WriteLine($"Target: Postgres, host={builder.Host}, database={builder.Database}.");
        }

        return target;
    }

    internal static async Task<bool> CheckOtherWritersAsync(
        bool isPostgres, DbConnection connection, bool allowOthers, TextWriter output, TextWriter error,
        CancellationToken cancellationToken)
    {
        if (isPostgres)
        {
            var hasBlockers = await ListPostgresSessionsAsync(connection, output, cancellationToken).ConfigureAwait(false);
            if (hasBlockers && !allowOthers)
            {
                error.WriteLine("Other Postgres sessions may be writers. Stop them or pass --allow-other-connections after reviewing the list.");
                return false;
            }
        }
        else
        {
            output.WriteLine("The runbook requires no other writer to be connected to SQLite.");
        }

        return true;
    }

    private static async Task<bool> ListPostgresSessionsAsync(
        DbConnection connection, TextWriter output, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT pid, usename, application_name, pg_catalog.host(client_addr), backend_type, state
            FROM pg_catalog.pg_stat_activity
            WHERE datname = pg_catalog.current_database() AND pid <> pg_catalog.pg_backend_pid()
            ORDER BY pid;
            """;

        output.WriteLine("Other Postgres sessions on this database:");
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var rowCount = 0;
        var hasBlockers = false;
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rowCount++;
            var backendType = reader.IsDBNull(4) ? null : reader.GetString(4);
            hasBlockers |= backendType is null or "client backend";
            output.WriteLine($"  pid={reader.GetInt32(0)} usename={ReadSessionText(reader, 1)} "
                + $"application_name={ReadSessionText(reader, 2)} client_addr={ReadSessionText(reader, 3)} "
                + $"backend_type={backendType ?? "<null>"} state={ReadSessionText(reader, 5)}");
        }

        if (rowCount == 0)
        {
            output.WriteLine("  None");
        }

        return hasBlockers;
    }

    private static string ReadSessionText(DbDataReader reader, int index) =>
        reader.IsDBNull(index) ? "<null>" : reader.GetString(index).Replace("\r", "\\r").Replace("\n", "\\n");

    private static RelationalDatabaseConnection? TargetError(TextWriter error, string message)
    {
        error.WriteLine(message);
        return null;
    }
}
