using System.CommandLine;
using System.CommandLine.Invocation;
using System.Data.Common;
using System.Text.Json;
using DeckFlow.Core.Knowledge;
using Microsoft.Data.Sqlite;
using Npgsql;

namespace DeckFlow.CLI;

internal static class CardIdentityCollisionRepairCommand
{
    private static readonly JsonSerializerOptions ReportJson = new() { WriteIndented = true };

    /// <summary>Creates the offline repair command.</summary>
    public static Command Create(
        Func<string, string?>? readEnvironment = null, TextWriter? output = null, TextWriter? error = null)
    {
        var command = new Command("repair-card-identity-collisions", "Preview, re-queue or check decks affected by card identity collisions.");
        var dryRun = new Option<bool>("--dry-run", "Preview the repair cohort (default).");
        var apply = new Option<bool>("--apply", "Re-queue the cohort while other writers are suspended.");
        var report = new Option<FileInfo?>("--report", "Apply report destination (default: timestamped JSON in the current directory).");
        var check = new Option<FileInfo?>("--check-outcome", "Read an apply report and classify its deck ids.");
        var db = new Option<FileInfo?>("--db", "Path to an existing SQLite database.");
        var postgres = new Option<string?>("--connection-string", $"Postgres connection string. Prefer {OfflineMaintenanceTarget.ConnectionStringVariable}.");
        var allowOthers = new Option<bool>("--allow-other-connections", "Proceed despite other Postgres sessions that may be clients.");

        foreach (var option in new Option[] { dryRun, apply, report, check, db, postgres, allowOthers })
        {
            command.AddOption(option);
        }

        command.SetHandler(async (InvocationContext invocation) =>
        {
            var args = invocation.ParseResult;
            invocation.ExitCode = await RunAsync(
                args.GetValueForOption(dryRun), args.GetValueForOption(apply), args.GetValueForOption(report),
                args.GetValueForOption(check), args.GetValueForOption(db), args.GetValueForOption(postgres),
                args.GetValueForOption(allowOthers), readEnvironment ?? Environment.GetEnvironmentVariable,
                output ?? Console.Out, error ?? Console.Error, invocation.GetCancellationToken()).ConfigureAwait(false);
        });
        return command;
    }

    private static async Task<int> RunAsync(
        bool dryRun, bool apply, FileInfo? reportFile, FileInfo? checkFile,
        FileInfo? sqliteFile, string? postgresOption, bool allowOthers,
        Func<string, string?> readEnvironment, TextWriter output, TextWriter error, CancellationToken cancellationToken)
    {
        if ((dryRun && apply) || (checkFile is not null && (dryRun || apply)))
        {
            return Fail(error, "--dry-run, --apply and --check-outcome are mutually exclusive.");
        }

        if (!apply && (reportFile is not null || allowOthers))
        {
            return Fail(error, "--report and --allow-other-connections require --apply.");
        }

        var target = OfflineMaintenanceTarget.Resolve(sqliteFile, postgresOption, readEnvironment, output, error,
            apply ? SqliteOpenMode.ReadWrite : SqliteOpenMode.ReadOnly);
        if (target is null)
        {
            return 1;
        }

        if (target.IsSqlite)
        {
            output.WriteLine("Host: local");
        }

        try
        {
            CardIdentityCollisionApplyReport? inputReport = null;
            if (checkFile is not null)
            {
                inputReport = await ReadOutcomeReportAsync(checkFile, error, cancellationToken).ConfigureAwait(false);
                if (inputReport is null)
                {
                    return 1;
                }
            }

            var repair = new CardIdentityCollisionRepair(target.IsPostgres);
            await using var connection = await target.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            if (inputReport is not null)
            {
                var outcomes = await repair.CheckOutcomeAsync(connection, inputReport, cancellationToken).ConfigureAwait(false);
                PrintOutcomes(outcomes, output);

                return 0;
            }

            if (!apply)
            {
                var counts = await repair.PreviewAsync(connection, cancellationToken).ConfigureAwait(false);
                PrintPreview(counts, output);

                return 0;
            }

            if (!await OfflineMaintenanceTarget.CheckOtherWritersAsync(
                    target.IsPostgres, connection, allowOthers, output, error, cancellationToken).ConfigureAwait(false))
            {
                return 1;
            }

            var reportPath = reportFile?.FullName ?? Path.GetFullPath($"card-identity-collision-repair-{DateTime.UtcNow:yyyyMMddTHHmmssfffffffZ}.json");
            if (SqlitePathGuard.IsDatabaseOrSidecar(reportPath, sqliteFile?.FullName))
            {
                return Fail(error, "--report must use a different path from --db or its SQLite sidecar files.");
            }

            return await ApplyAsync(repair, connection, reportPath, output, error, cancellationToken).ConfigureAwait(false);
        }
        catch (PostgresException ex)
        {
            return Fail(error, $"Postgres rejected the repair command (SQLSTATE {ex.SqlState}).");
        }
        catch (NpgsqlException)
        {
            return Fail(error, "Postgres connection or command failed.");
        }
        catch (JsonException)
        {
            return Fail(error, "Could not read --check-outcome as apply report JSON.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or SqliteException)
        {
            return Fail(error, $"Repair command failed: {ex.Message}");
        }
    }

    private static async Task<CardIdentityCollisionApplyReport?> ReadOutcomeReportAsync(
        FileInfo checkFile, TextWriter error, CancellationToken cancellationToken)
    {
        await using var stream = checkFile.OpenRead();
        var inputReport = await JsonSerializer.DeserializeAsync<CardIdentityCollisionApplyReport>(
            stream, ReportJson, cancellationToken).ConfigureAwait(false);
        if (inputReport is null || inputReport.AppliedUtc.Kind != DateTimeKind.Utc
            || inputReport.DeckQueueIds is null || inputReport.DeckQueueIds.Any(id => id <= 0)
            || inputReport.DeckQueueIds.Distinct().Count() != inputReport.DeckQueueIds.Count)
        {
            error.WriteLine("--check-outcome requires an apply report with a UTC timestamp and distinct positive deck_queue ids.");
            return null;
        }

        return inputReport;
    }

    private static void PrintOutcomes(IReadOnlyList<CardIdentityCollisionOutcome> outcomes, TextWriter output)
    {
        foreach (var outcome in outcomes)
        {
            output.WriteLine($"deck_queue id={outcome.DeckQueueId}: {outcome.Classification}");
        }

        output.WriteLine($"Total decks: {outcomes.Count}");
        foreach (var group in outcomes.GroupBy(outcome => outcome.Classification).OrderBy(group => group.Key, StringComparer.Ordinal))
        {
            output.WriteLine($"  {group.Key}: {group.Count()}");
        }
    }

    private static void PrintPreview(IReadOnlyList<CardIdentityCollisionCount> counts, TextWriter output)
    {
        foreach (var group in counts.GroupBy(row => (row.CardKey, row.Board)))
        {
            var reasons = group.Where(row => row.Skipped > 0).Select(row => $"{row.SkipReason ?? "<none>"}={row.Skipped}");
            var breakdown = string.Join(", ", reasons);
            output.WriteLine($"{group.Key.CardKey} / {group.Key.Board}: eligible={group.Sum(row => row.Eligible)}, "
                + $"pending={group.Sum(row => row.Pending)}, skipped={group.Sum(row => row.Skipped)}"
                + (breakdown.Length > 0 ? $" ({breakdown})" : string.Empty));
        }

        if (counts.Count == 0)
        {
            output.WriteLine("No matching decks.");
        }
    }

    private static async Task<int> ApplyAsync(
        CardIdentityCollisionRepair repair, DbConnection connection, string reportPath,
        TextWriter output, TextWriter error, CancellationToken cancellationToken)
    {
        if (Path.Exists(reportPath))
        {
            return Fail(error, $"--report destination already exists: {reportPath}");
        }

        var stagedPath = $"{reportPath}.{Guid.NewGuid():N}.tmp";
        var created = false;
        var staged = false;
        var committed = false;
        try
        {
            var report = await repair.ApplyAsync(connection, async (value, token) =>
            {
                await using (var stream = new FileStream(stagedPath, FileMode.CreateNew, FileAccess.Write))
                {
                    created = true;
                    await JsonSerializer.SerializeAsync(stream, value, ReportJson, token).ConfigureAwait(false);
                    stream.Flush(flushToDisk: true);
                }

                staged = true;
            }, cancellationToken).ConfigureAwait(false);

            committed = true;
            output.WriteLine($"Re-queued decks: {report.DeckQueueIds.Count}");
            try
            {
                File.Move(stagedPath, reportPath);
                output.WriteLine($"Report: {reportPath}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                error.WriteLine($"APPLIED — report kept at {stagedPath}; move failed: {ex.Message}");
            }

            return 0;
        }
        finally
        {
            if (staged && !committed)
            {
                error.WriteLine($"Apply commit could not be confirmed. Staged report kept at {stagedPath}.");
            }
            else if (created && !staged)
            {
                try
                {
                    File.Delete(stagedPath);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    error.WriteLine($"Could not remove the incomplete report at {stagedPath}.");
                }
            }
        }
    }

    private static int Fail(TextWriter error, string message)
    {
        error.WriteLine(message);
        return 1;
    }
}
