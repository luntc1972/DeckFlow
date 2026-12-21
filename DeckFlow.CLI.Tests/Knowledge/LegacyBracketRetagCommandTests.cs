using System.CommandLine;
using System.Text.Json;
using DeckFlow.CLI;
using DeckFlow.CLI.AgentTools;
using DeckFlow.ContentIngestion;
using DeckFlow.Core.Content;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Knowledge;
using Microsoft.Data.Sqlite;

namespace DeckFlow.Core.Tests.Knowledge;

public sealed class LegacyBracketRetagCommandTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("deckflow-retag-cli-").FullName;

    private string DatabasePath => Path.Combine(_directory, "content.db");
    private string PreviewPath => Path.Combine(_directory, "preview.json");
    private string ApplyPath => Path.Combine(_directory, "apply.json");

    [Fact]
    public async Task Preview_WritesSelectedKeyToReport()
    {
        var sources = new ContentSourceStore(DatabasePath);
        var videos = new ContentVideoStore(DatabasePath);
        var sourceId = await sources.InsertSourceAsync("test-channel", "Test channel", ContentSourceType.Youtube,
            "https://www.youtube.com/@test-channel");
        var videoId = await videos.InsertVideoAsync(sourceId, "legacy-video", null, "Test video",
            "https://www.youtube.com/watch?v=legacy-video", null, TranscriptStatus.Pending);
        await videos.InsertTagAsync(videoId, ContentTagDimension.Bracket, "Optimized");

        // Preview must work even when the configured distillation provider cannot be resolved.
        var result = await InvokeAsync(["--db", DatabasePath, "--report", PreviewPath], provider: "unsupported");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains(PreviewPath, result.Output);
        using var saved = JsonDocument.Parse(await File.ReadAllTextAsync(PreviewPath));
        var item = Assert.Single(saved.RootElement.GetProperty("Items").EnumerateArray());
        Assert.Equal(ContentSourceType.Youtube, item.GetProperty("KeyType").GetString());
        Assert.Equal("legacy-video", item.GetProperty("Key").GetString());
    }

    [Fact]
    public async Task Preview_EmptyDatabase_RefusesWithoutCreatingTables()
    {
        await File.WriteAllBytesAsync(DatabasePath, []);

        var result = await InvokeAsync(["--db", DatabasePath, "--report", PreviewPath]);

        Assert.Equal(2, result.ExitCode);
        Assert.Contains("content schema", result.Error);
        await using var connection = new SqliteConnection($"Data Source={DatabasePath};Mode=ReadOnly;Pooling=False");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table';";
        Assert.Equal(0L, (long)(await command.ExecuteScalarAsync())!);
    }

    [Fact]
    public async Task Preview_ReportSymlinkToDatabase_RefusesWithoutOverwritingDatabase()
    {
        await new ContentVideoStore(DatabasePath).EnsureSchemaAsync();
        using var connection = new SqliteConnection($"Data Source={DatabasePath}");
        SqliteConnection.ClearPool(connection);
        var original = await File.ReadAllBytesAsync(DatabasePath);
        try
        {
            File.CreateSymbolicLink(PreviewPath, DatabasePath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Why: Some test hosts, including Windows without symlink privileges, cannot create symlinks.
            return;
        }

        var result = await InvokeAsync(["--db", DatabasePath, "--report", PreviewPath]);

        Assert.Equal(2, result.ExitCode);
        SqliteConnection.ClearPool(connection);
        Assert.Equal(original, await File.ReadAllBytesAsync(DatabasePath));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Preview_DatabaseAlias_RefusesWithoutOverwritingDatabase(bool linkDirectory)
    {
        await new ContentVideoStore(DatabasePath).EnsureSchemaAsync();
        SqliteConnection.ClearAllPools();
        var original = await File.ReadAllBytesAsync(DatabasePath);
        var linkPath = Path.Combine(_directory, "link");
        try
        {
            if (linkDirectory)
            {
                Directory.CreateSymbolicLink(linkPath, _directory);
            }
            else
            {
                File.CreateSymbolicLink(linkPath, DatabasePath);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Why: Some test hosts, including Windows without symlink privileges, cannot create symlinks.
            return;
        }

        var result = await InvokeAsync(linkDirectory
            ? ["--db", DatabasePath, "--report", Path.Combine(linkPath, "content.db")]
            : ["--db", linkPath, "--report", DatabasePath]);

        SqliteConnection.ClearAllPools();
        Assert.Equal(2, result.ExitCode);
        Assert.Equal(original, await File.ReadAllBytesAsync(DatabasePath));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MissingDatabase_RefusesWithoutCreatingFile(bool apply)
    {
        var args = new List<string> { "--db", DatabasePath, "--report", apply ? ApplyPath : PreviewPath };
        if (apply)
        {
            await File.WriteAllTextAsync(PreviewPath,
                JsonSerializer.Serialize(new { FormatVersion = 1, Items = new[] { new { KeyType = ContentSourceType.Youtube, Key = "legacy-video" } } }));
            args.AddRange(["--apply", "--expect-report", PreviewPath]);
        }

        var result = await InvokeAsync(args.ToArray(), provider: "claude");

        Assert.Equal(2, result.ExitCode);
        Assert.Contains(DatabasePath, result.Error);
        Assert.False(File.Exists(DatabasePath));
    }

    [Fact]
    public async Task Apply_WithoutExpectedReport_RefusesBeforeCreatingDatabaseOrReport()
    {
        var result = await InvokeAsync(["--db", DatabasePath, "--apply", "--report", ApplyPath]);

        Assert.Equal(2, result.ExitCode);
        Assert.Contains("--apply requires --expect-report.", result.Error);
        Assert.False(File.Exists(DatabasePath));
        Assert.False(File.Exists(ApplyPath));
    }

    [Fact]
    public async Task Apply_WithMeteredProvider_WritesRefusalWithoutInitializingDatabase()
    {
        await File.WriteAllTextAsync(DatabasePath, string.Empty);
        await File.WriteAllTextAsync(PreviewPath,
            JsonSerializer.Serialize(new { FormatVersion = 1, Items = new[] { new { KeyType = ContentSourceType.Youtube, Key = "legacy-video" } } }));

        var result = await InvokeAsync(
            ["--db", DatabasePath, "--apply", "--expect-report", PreviewPath, "--report", ApplyPath], provider: "openai");

        Assert.Equal(2, result.ExitCode);
        Assert.Contains("subscription LLM provider", result.Error);
        Assert.Contains(ApplyPath, result.Output);
        Assert.Equal(0L, new FileInfo(DatabasePath).Length);
        using var saved = JsonDocument.Parse(await File.ReadAllTextAsync(ApplyPath));
        Assert.Contains("subscription LLM provider", saved.RootElement.GetProperty("RefusalReason").GetString()!);
        Assert.Equal(0, saved.RootElement.GetProperty("Items").GetArrayLength());
    }

    [Fact]
    public async Task Apply_WithInvalidPreview_RefusesWithoutInitializingDatabase()
    {
        await File.WriteAllTextAsync(DatabasePath, string.Empty);
        await File.WriteAllTextAsync(PreviewPath, "{");

        var result = await InvokeAsync(
            ["--db", DatabasePath, "--apply", "--expect-report", PreviewPath, "--report", ApplyPath], provider: "claude");

        Assert.Equal(2, result.ExitCode);
        Assert.Contains("A readable preview", result.Error);
        Assert.True(File.Exists(ApplyPath));
        Assert.Equal(0L, new FileInfo(DatabasePath).Length);
    }

    [Fact]
    public async Task Apply_InvalidPreviewAndMissingReportParent_RefusesWithoutChangingDatabase()
    {
        await new ContentVideoStore(DatabasePath).EnsureSchemaAsync();
        await File.WriteAllTextAsync(PreviewPath, "{");
        SqliteConnection.ClearAllPools();
        var original = await File.ReadAllBytesAsync(DatabasePath);
        var reportPath = Path.Combine(_directory, "missing", "apply.json");

        var result = await InvokeAsync(
            ["--db", DatabasePath, "--apply", "--expect-report", PreviewPath, "--report", reportPath], provider: "claude");

        SqliteConnection.ClearAllPools();
        Assert.Equal(2, result.ExitCode);
        Assert.Contains(reportPath, result.Error);
        Assert.False(File.Exists(reportPath));
        Assert.Equal(original, await File.ReadAllBytesAsync(DatabasePath));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Apply_ReportWithReviewedPreviewBytes_RefusesBeforeRedistilling(bool symbolicLink)
    {
        var sources = new ContentSourceStore(DatabasePath);
        var videos = new ContentVideoStore(DatabasePath);
        var sourceId = await sources.InsertSourceAsync("test-channel", "Test channel", ContentSourceType.Youtube,
            "https://www.youtube.com/@test-channel");
        var videoId = await videos.InsertVideoAsync(sourceId, "legacy-video", null, "Test video",
            "https://www.youtube.com/watch?v=legacy-video", null, TranscriptStatus.Pending);
        await videos.InsertTagAsync(videoId, ContentTagDimension.Bracket, "Optimized");
        var preview = await InvokeAsync(["--db", DatabasePath, "--report", PreviewPath]);
        Assert.Equal(0, preview.ExitCode);
        Assert.Contains("Preview selected 1 item(s).", preview.Output);

        if (symbolicLink)
        {
            try
            {
                File.CreateSymbolicLink(ApplyPath, PreviewPath);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Why: Symlink creation can be unavailable on this test host.
                return;
            }
        }
        else
        {
            File.Copy(PreviewPath, ApplyPath);
        }

        SqliteConnection.ClearAllPools();
        var reviewedBytes = await File.ReadAllBytesAsync(PreviewPath);
        var databaseBytes = await File.ReadAllBytesAsync(DatabasePath);

        var result = await InvokeAsync(
            ["--db", DatabasePath, "--apply", "--expect-report", PreviewPath, "--report", ApplyPath], provider: "claude");

        SqliteConnection.ClearAllPools();
        Assert.Equal(2, result.ExitCode);
        Assert.Contains("--report must differ from the SQLite database and the reviewed preview report.", result.Error);
        Assert.Empty(result.Output);
        Assert.Equal(reviewedBytes, await File.ReadAllBytesAsync(PreviewPath));
        Assert.Equal(reviewedBytes, await File.ReadAllBytesAsync(ApplyPath));
        Assert.Equal(databaseBytes, await File.ReadAllBytesAsync(DatabasePath));
    }

    /// <summary>Rejects report destinations reserved for SQLite sidecar files.</summary>
    [Theory]
    [InlineData("-wal")]
    [InlineData("-shm")]
    [InlineData("-journal")]
    public async Task Preview_WithSQLiteSidecarReportPath_Refuses(string suffix)
    {
        var reportPath = DatabasePath + suffix;
        var result = await InvokeAsync(["--db", DatabasePath, "--report", reportPath]);

        Assert.Equal(2, result.ExitCode);
        Assert.Contains("--report must differ from the SQLite database and the reviewed preview report.", result.Error);
    }

    [Fact]
    public async Task Apply_WithUnreadableReportDestination_Refuses()
    {
        await File.WriteAllTextAsync(PreviewPath, """{"FormatVersion":1,"Items":[]}""");
        using var lockedReport = File.Open(ApplyPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);

        var result = await InvokeAsync(
            ["--db", DatabasePath, "--apply", "--expect-report", PreviewPath, "--report", ApplyPath], provider: "claude");

        Assert.Equal(2, result.ExitCode);
        Assert.Contains($"Cannot write the apply report at '{ApplyPath}':", result.Error);
    }

    public void Dispose()
    {
        using var connection = new SqliteConnection($"Data Source={DatabasePath}");
        SqliteConnection.ClearPool(connection);
        Directory.Delete(_directory, recursive: true);
    }

    private static async Task<(int ExitCode, string Output, string Error)> InvokeAsync(string[] args, string? provider = null)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var root = new RootCommand();
        root.AddCommand(LegacyBracketRetagCommand.Create(
            name => name == LlmDistillationProviderFactory.EnvironmentVariableName ? provider : null, output, error));

        var exitCode = await AgentToolCommandLine.InvokeAsync(root, ["retag-legacy-bracket-content", .. args]);
        return (exitCode, output.ToString(), error.ToString());
    }
}
