using System.CommandLine;
using System.CommandLine.Invocation;
using DeckFlow.Core.Content;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Orchestration;
using DeckFlow.Core.Storage;
using static DeckFlow.CLI.ContentKbCommandRunners;

namespace DeckFlow.CLI;

/// <summary>Defines the command that previews or applies legacy bracket retagging.</summary>
internal static class LegacyBracketRetagCommand
{
    private const string ConnectionStringVariable = "DECKFLOW_DATABASE_CONNECTION_STRING";

    /// <summary>Creates the retag command. Tests can supply isolated environment and output streams.</summary>
    public static Command Create(
        Func<string, string?>? readEnvironment = null, TextWriter? output = null, TextWriter? error = null)
    {
        var getEnvironment = readEnvironment ?? Environment.GetEnvironmentVariable;
        var standardOutput = output ?? Console.Out;
        var standardError = error ?? Console.Error;

        var command = new Command("retag-legacy-bracket-content", "Preview or re-distill content with legacy Commander bracket tags.");
        var db = new Option<FileInfo?>("--db", "SQLite database (default: artifacts/content-kb.db).");
        var postgres = new Option<string?>("--connection-string", $"Postgres connection string. Prefer {ConnectionStringVariable}.");
        var report = new Option<FileInfo?>("--report", "Output JSON report (default: timestamped file in the current directory).");
        var published = new Option<DirectoryInfo?>("--published-root", "Published Markdown directory to scan for preview gaps.");
        var apply = new Option<bool>("--apply", "Re-distill items from the reviewed preview. The default mode is preview.");
        var expected = new Option<FileInfo?>("--expect-report", "Reviewed preview JSON report (required for apply).");
        foreach (var option in new Option[] { db, postgres, report, published, apply, expected })
        {
            command.AddOption(option);
        }

        command.SetHandler(async (InvocationContext invocation) =>
        {
            var args = invocation.ParseResult;
            invocation.ExitCode = await RunAsync(
                args.GetValueForOption(db), args.GetValueForOption(postgres), args.GetValueForOption(report),
                args.GetValueForOption(published), args.GetValueForOption(apply), args.GetValueForOption(expected),
                getEnvironment, standardOutput, standardError, invocation.GetCancellationToken()).ConfigureAwait(false);
        });
        return command;
    }

    private static async Task<int> RunAsync(
        FileInfo? db, string? postgresOption, FileInfo? reportFile, DirectoryInfo? publishedRoot, bool apply,
        FileInfo? expected, Func<string, string?> readEnvironment, TextWriter output, TextWriter error, CancellationToken ct)
    {
        if (apply && expected is null)
        {
            error.WriteLine("--apply requires --expect-report.");
            return 2;
        }

        var environmentConnectionString = readEnvironment(ConnectionStringVariable);
        if (!string.IsNullOrWhiteSpace(environmentConnectionString) && postgresOption is not null)
        {
            error.WriteLine($"--connection-string cannot be combined with {ConnectionStringVariable}.");
            return 2;
        }

        var postgres = string.IsNullOrWhiteSpace(environmentConnectionString) ? postgresOption : environmentConnectionString;
        if (db is not null && !string.IsNullOrWhiteSpace(postgres))
        {
            error.WriteLine($"--db cannot be combined with --connection-string or {ConnectionStringVariable}.");
            return 2;
        }

        try
        {
            var sqlitePath = string.IsNullOrWhiteSpace(postgres) ? ContentKbCliPaths.ResolveDatabasePath(db) : null;
            var reportPath = reportFile?.FullName ?? Path.GetFullPath(
                $"legacy-bracket-retag-{(apply ? "apply" : "preview")}-{DateTime.UtcNow:yyyyMMdd-HHmmss-fffffff}.json");
            var pathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (string.Equals(reportPath, expected?.FullName, pathComparison)
                || string.Equals(reportPath, sqlitePath, pathComparison)
                || (sqlitePath is not null && (
                    string.Equals(reportPath, sqlitePath + "-wal", pathComparison)
                    || string.Equals(reportPath, sqlitePath + "-shm", pathComparison)
                    || string.Equals(reportPath, sqlitePath + "-journal", pathComparison)))
                || ReportContainsProtectedContent(reportPath, apply ? expected?.FullName : null))
            {
                error.WriteLine("--report must differ from the SQLite database and the reviewed preview report.");
                return 2;
            }

            if (sqlitePath is not null && !File.Exists(sqlitePath))
            {
                error.WriteLine($"SQLite database does not exist: {sqlitePath}");
                return 2;
            }

            var connection = sqlitePath is not null
                ? RelationalDatabaseConnection.FromSqlitePath(sqlitePath)
                : new RelationalDatabaseConnection(RelationalDatabaseProvider.Postgres,
                    PostgresConnectionStringNormalizer.Normalize(postgres!));
            var provider = readEnvironment(LlmDistillationProviderFactory.EnvironmentVariableName);
            var isSubscriptionProvider = LlmDistillationProviderFactory.IsSubscriptionProvider(provider);
            using var llmHttpClient = apply && isSubscriptionProvider ? new HttpClient { Timeout = TimeSpan.FromMinutes(15) } : null;

            // Construct the real distiller and resolve its artifact root only after the reviewed keys have been validated.
            var orchestrator = new DeferredDistillOrchestrator(() => CreateConnectionOrchestrator(
                connection,
                llmHttpClient is null ? Path.GetTempPath() : ContentKbCliPaths.ResolveArtifactRoot(db, readEnvironment),
                distiller: llmHttpClient is null ? new ThrowingLlmDistillationService() : LlmDistillationProviderFactory.Resolve(provider, llmHttpClient),
                lister: new ThrowingYouTubeChannelVideoLister(),
                transcriptSource: new ThrowingTranscriptSource(),
                chunker: new ThrowingFfmpegAudioChunker()));
            var retag = new LegacyBracketRetag(new ContentVideoStore(connection), orchestrator);

            if (!apply)
            {
                var preview = await retag.PreviewAsync(reportPath, publishedRoot?.FullName, ct).ConfigureAwait(false);
                output.WriteLine($"Preview selected {preview.Items.Count} item(s).");
                output.WriteLine($"Report: {reportPath}");
                return 0;
            }

            var result = await retag.ApplyAsync(expected!.FullName, reportPath, isSubscriptionProvider, ct).ConfigureAwait(false);
            if (result.RefusalReason is not null)
            {
                error.WriteLine($"Apply refused: {result.RefusalReason}");
                output.WriteLine($"Report: {reportPath}");
                return 2;
            }

            var distilled = result.Items.Count(item => item.Outcome == RedistillItemResult.Distilled);
            output.WriteLine($"Apply distilled {distilled} of {result.Items.Count} item(s).");
            output.WriteLine($"Report: {reportPath}");
            return distilled == result.Items.Count ? 0 : 1;
        }
        catch (Exception exception) when (exception is MissingContentSchemaException or RetagReportDestinationException)
        {
            error.WriteLine(exception.Message);
            return 2;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static bool ReportContainsProtectedContent(string reportPath, string? previewPath)
    {
        if (!File.Exists(reportPath))
        {
            return false;
        }

        const FileShare share = FileShare.ReadWrite | FileShare.Delete;
        try
        {
            using var report = File.Open(reportPath, FileMode.Open, FileAccess.Read, share);
            var sqliteHeader = "SQLite format 3\0"u8;
            Span<byte> header = stackalloc byte[sqliteHeader.Length];
            if (report.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) == header.Length
                && header.SequenceEqual(sqliteHeader))
            {
                return true;
            }

            if (previewPath is null)
            {
                return false;
            }

            FileStream preview;
            try
            {
                preview = File.Open(previewPath, FileMode.Open, FileAccess.Read, share);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Why: Apply already handles an unreadable reviewed preview as a refusal.
                return false;
            }

            using (preview)
            {
                if (report.Length != preview.Length)
                {
                    return false;
                }

                report.Position = 0;
                Span<byte> reportBuffer = stackalloc byte[4096];
                Span<byte> previewBuffer = stackalloc byte[4096];
                int count;
                while ((count = report.ReadAtLeast(reportBuffer, reportBuffer.Length, throwOnEndOfStream: false)) > 0)
                {
                    if (preview.ReadAtLeast(previewBuffer, count, throwOnEndOfStream: false) != count
                        || !reportBuffer[..count].SequenceEqual(previewBuffer[..count]))
                    {
                        return false;
                    }
                }

                return preview.ReadByte() == -1;
            }
        }
        catch (Exception exception) when (previewPath is not null && exception is IOException or UnauthorizedAccessException)
        {
            throw new RetagReportDestinationException(reportPath, exception);
        }
    }

    private sealed class DeferredDistillOrchestrator(Func<IDistillOrchestrator> create) : IDistillOrchestrator
    {
        private readonly Lazy<IDistillOrchestrator> _inner = new(create);

        public Task<RedistillItemResult> RedistillItemAsync(
            string keyType, string key, bool isSubscriptionProvider, IOrchestratorProgress? progress = null,
            CancellationToken cancellationToken = default)
            => _inner.Value.RedistillItemAsync(keyType, key, isSubscriptionProvider, progress, cancellationToken);

        public Task<DistillResult> DistillAsync(
            int limit, bool dryRun, bool isSubscriptionProvider, bool redistill = false,
            IReadOnlyList<string>? videoIds = null, IOrchestratorProgress? progress = null,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }
}
