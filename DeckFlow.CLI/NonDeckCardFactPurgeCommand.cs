using System.CommandLine;
using System.CommandLine.Invocation;
using System.Data.Common;
using System.Diagnostics;
using System.Text.Json;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Storage;
using Microsoft.Data.Sqlite;
using Npgsql;

namespace DeckFlow.CLI;

internal static class NonDeckCardFactPurgeCommand
{
    private const string ConnectionStringVariable = "DECKFLOW_DATABASE_CONNECTION_STRING";
    private const string ProviderVariable = "DECKFLOW_DATABASE_PROVIDER";
    private static readonly JsonSerializerOptions ReportJson = new() { WriteIndented = true };

    /// <summary>Creates the offline purge command. Tests can supply isolated environment and output streams.</summary>
    public static Command Create(
        Func<string, string?>? readEnvironment = null, TextWriter? output = null, TextWriter? error = null)
    {
        var getEnvironment = readEnvironment ?? Environment.GetEnvironmentVariable;
        var standardOutput = output ?? Console.Out;
        var standardError = error ?? Console.Error;

        var command = new Command("purge-non-deck-card-facts", "Purge stored non-deck card facts while the database is offline to other writers.");
        var dryRun = new Option<bool>("--dry-run", "Run the purge and roll back (default).");
        var apply = new Option<bool>("--apply", "Commit the purge after verifying the reviewed report.");
        var expected = new Option<FileInfo?>("--expect-report", "Reviewed dry-run JSON report (required for apply).");
        var report = new Option<FileInfo?>("--report", "Output report file (default: timestamped JSON in the current directory).");
        var db = new Option<FileInfo?>("--db", "Path to an existing SQLite database.");
        var postgres = new Option<string?>("--connection-string", $"Postgres connection string. Prefer {ConnectionStringVariable}.");
        var allowOthers = new Option<bool>("--allow-other-connections", "Proceed despite other Postgres sessions that may be clients.");
        var lists = new Option<DirectoryInfo?>("--lists-dir", "Directory containing both lists (default: shipped Knowledge/Data).");

        foreach (var option in new Option[] { dryRun, apply, expected, report, db, postgres, allowOthers, lists })
        {
            command.AddOption(option);
        }

        command.SetHandler(async (InvocationContext invocation) =>
        {
            var args = invocation.ParseResult;
            invocation.ExitCode = await RunAsync(
                args.GetValueForOption(dryRun), args.GetValueForOption(apply),
                args.GetValueForOption(expected), args.GetValueForOption(report),
                args.GetValueForOption(db), args.GetValueForOption(postgres),
                args.GetValueForOption(allowOthers), args.GetValueForOption(lists),
                getEnvironment, standardOutput, standardError, invocation.GetCancellationToken()).ConfigureAwait(false);
        });
        return command;
    }

    private static async Task<int> RunAsync(
        bool dryRun, bool apply, FileInfo? expectedFile, FileInfo? reportFile,
        FileInfo? sqliteFile, string? postgresOption, bool allowOthers, DirectoryInfo? listsDir,
        Func<string, string?> readEnvironment, TextWriter output, TextWriter error, CancellationToken cancellationToken)
    {
        if (dryRun && apply)
        {
            return Fail(error, "--dry-run and --apply are mutually exclusive.");
        }

        if (apply != (expectedFile is not null))
        {
            return Fail(error, apply ? "--apply requires --expect-report." : "--expect-report requires --apply.");
        }

        var environmentConnectionString = readEnvironment(ConnectionStringVariable);
        var hasEnvironment = !string.IsNullOrWhiteSpace(environmentConnectionString);
        if (hasEnvironment && postgresOption is not null)
        {
            return Fail(error, $"--connection-string cannot be combined with {ConnectionStringVariable}.");
        }

        var postgresConnectionString = hasEnvironment ? environmentConnectionString : postgresOption;
        if (sqliteFile is not null && !string.IsNullOrWhiteSpace(postgresConnectionString))
        {
            return Fail(error, $"--db cannot be combined with --connection-string or {ConnectionStringVariable}.");
        }

        if (sqliteFile is null && string.IsNullOrWhiteSpace(postgresConnectionString))
        {
            return Fail(error, $"Specify --db, --connection-string, or {ConnectionStringVariable}.");
        }

        var providerText = readEnvironment(ProviderVariable);
        if (hasEnvironment && (!Enum.TryParse<RelationalDatabaseProvider>(providerText, ignoreCase: true, out var provider)
            || provider != RelationalDatabaseProvider.Postgres))
        {
            return Fail(error, $"Set {ProviderVariable}=Postgres to use {ConnectionStringVariable} for this command.");
        }

        RelationalDatabaseConnection target;
        if (sqliteFile is not null)
        {
            target = new RelationalDatabaseConnection(RelationalDatabaseProvider.Sqlite,
                new SqliteConnectionStringBuilder
                {
                    DataSource = sqliteFile.FullName,
                    Mode = SqliteOpenMode.ReadWrite,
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
                return Fail(error, "Invalid Postgres connection string.");
            }

            if (string.IsNullOrWhiteSpace(builder.Host))
            {
                return Fail(error, "The Postgres connection string must specify a host.");
            }

            if (string.IsNullOrEmpty(builder.Database))
            {
                builder.Database = builder.Username ?? readEnvironment("PGUSER") ?? Environment.UserName;
            }

            target = new RelationalDatabaseConnection(RelationalDatabaseProvider.Postgres, builder.ConnectionString);
            output.WriteLine($"Target: Postgres, host={builder.Host}, database={builder.Database}.");
        }

        var reportPath = reportFile?.FullName ?? Path.GetFullPath(
            $"non-deck-card-fact-purge-{(apply ? "apply" : "dry-run")}-{DateTime.UtcNow:yyyyMMdd-HHmmss-fffffff}.json");
        var pathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (string.Equals(expectedFile?.FullName, reportPath, pathComparison))
        {
            return Fail(error, "--report must use a different path from --expect-report.");
        }

        if (sqliteFile is not null && (string.Equals(sqliteFile.FullName, reportPath, pathComparison)
            || string.Equals(sqliteFile.FullName + "-wal", reportPath, pathComparison)
            || string.Equals(sqliteFile.FullName + "-shm", reportPath, pathComparison)
            || string.Equals(sqliteFile.FullName + "-journal", reportPath, pathComparison)))
        {
            return Fail(error, "--report must use a different path from --db or its SQLite sidecar files.");
        }

        if (Directory.Exists(reportPath))
        {
            return Fail(error, $"--report destination is a directory: {reportPath}");
        }

        if (!Directory.Exists(Path.GetDirectoryName(reportPath)))
        {
            return Fail(error, $"--report parent directory does not exist: {reportPath}");
        }

        var temporaryReport = reportPath + $".{Guid.NewGuid():N}.tmp";
        var stagedReport = false;
        var completed = false;
        try
        {
            NonDeckCardFactPurgeReport? expectedReport = null;
            if (expectedFile is not null)
            {
                await using var input = expectedFile.OpenRead();
                expectedReport = await JsonSerializer.DeserializeAsync<NonDeckCardFactPurgeReport>(
                    input, ReportJson, cancellationToken).ConfigureAwait(false);
                if (expectedReport is null)
                {
                    return Fail(error, "--expect-report must contain a purge report.");
                }
            }

            var lists = NonDeckCardLists.Load(listsDir?.FullName);
            await using var connection = await target.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            if (target.IsPostgres)
            {
                var hasBlockers = await ListPostgresSessionsAsync(connection, output, cancellationToken).ConfigureAwait(false);
                if (hasBlockers && !allowOthers)
                {
                    return Fail(error, "Other Postgres sessions may be writers. Stop them or pass --allow-other-connections after reviewing the list.");
                }
            }
            else
            {
                output.WriteLine("The runbook requires no other writer to be connected to SQLite.");
            }

            NonDeckCardFactPurgeReport report;
            await using (var stream = new FileStream(temporaryReport, FileMode.CreateNew, FileAccess.Write))
            {
                stagedReport = true;
                var mode = apply ? NonDeckCardFactPurgeMode.Apply : NonDeckCardFactPurgeMode.DryRun;
                var stopwatch = Stopwatch.StartNew();
                var purge = new NonDeckCardFactPurge(target)
                {
                    Progress = message =>
                    {
                        var elapsed = stopwatch.Elapsed;
                        var timestamp = elapsed.TotalHours >= 1
                            ? FormattableString.Invariant($"{(long)elapsed.TotalHours:00}:{elapsed.Minutes:00}:{elapsed.Seconds:00}")
                            : FormattableString.Invariant($"{elapsed.Minutes:00}:{elapsed.Seconds:00}");
                        output.WriteLine($"[{timestamp}] {message}");
                        output.Flush();
                    },
                };
                report = await purge.RunAsync(
                    connection, lists, mode, expectedReport, cancellationToken).ConfigureAwait(false);
                completed = true;
                PrintSummary(output, report, apply);
                await JsonSerializer.SerializeAsync(stream, report, ReportJson, CancellationToken.None).ConfigureAwait(false);
            }

            File.Move(temporaryReport, reportPath, overwrite: true);
            stagedReport = false;
            output.WriteLine($"Report: {reportPath}");
            return 0;
        }
        catch (Exception ex) when (apply && completed && stagedReport)
        {
            error.WriteLine($"APPLIED — report kept at {temporaryReport}; move failed: {ex.Message}");
            return 0;
        }
        catch (PostgresException ex)
        {
            return Fail(error, $"Postgres rejected the purge command (SQLSTATE {ex.SqlState}).");
        }
        catch (NpgsqlException)
        {
            return Fail(error, "Postgres connection or command failed.");
        }
        catch (JsonException)
        {
            return Fail(error, "Could not read --expect-report as purge report JSON.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or SqliteException)
        {
            var message = completed ? "Could not publish the report" : "Purge failed";
            return Fail(error, $"{message}: {ex.Message}");
        }
        finally
        {
            if (stagedReport && !(apply && completed))
            {
                try
                {
                    File.Delete(temporaryReport);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    error.WriteLine($"Could not remove the temporary report at {temporaryReport}.");
                }
            }
        }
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

    private static void PrintSummary(TextWriter output, NonDeckCardFactPurgeReport report, bool apply)
    {
        output.WriteLine(apply ? "APPLIED" : "DRY RUN ROLLED BACK");
        output.WriteLine($"Eligible cards: {report.EligibleCardIds.Count}");
        output.WriteLine($"Skipped cards: {report.SkippedCards.Count}");
        foreach (var group in report.SkippedCards.GroupBy(skip => skip.Reason).OrderBy(group => group.Key, StringComparer.Ordinal))
        {
            output.WriteLine($"  {group.Key}: {group.Count()}");
        }

        foreach (var (table, count) in report.TableCounts)
        {
            output.WriteLine($"  {table}: {count.Deleted} deleted, {count.Updated} updated");
        }
    }

    private static int Fail(TextWriter error, string message)
    {
        error.WriteLine(message);
        return 1;
    }
}
