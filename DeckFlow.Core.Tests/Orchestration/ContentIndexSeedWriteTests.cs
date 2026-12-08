using System.Text;
using System.Text.Json;
using DeckFlow.Core.Content;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Orchestration;
using DeckFlow.Core.Storage;
using Microsoft.Data.Sqlite;

namespace DeckFlow.Core.Tests;

/// <summary>
/// Pins the byte-shape, LF guarantee, and approved-only membership of
/// <see cref="IContentIndexExporter.ExportIndexToFileAsync"/>.
/// </summary>
public sealed class ContentIndexSeedWriteTests : IDisposable
{
    private static void ClearPool(string path) => SqliteConnection.ClearPool(new SqliteConnection($"Data Source={Path.GetFullPath(path)}"));
    private readonly string _dbPath;
    private readonly string _tempDir;
    private readonly ContentSiteIndexStore _indexStore;

    public ContentIndexSeedWriteTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"deckflow-seed-write-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _dbPath = Path.Combine(_tempDir, "index.db");
        _indexStore = new ContentSiteIndexStore(_dbPath);
    }

    public void Dispose()
    {
        ClearPool(_dbPath);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        try { Directory.Delete(_tempDir, recursive: true); }
        catch { /* best-effort cleanup */ }
    }

    [Fact]
    public async Task ExportIndexToFileAsync_NullRows_ThrowsAndPreservesPreviousSeed()
    {
        var orchestrator = CreateOrchestrator(_indexStore);
        var seedPath = Path.Combine(_tempDir, "index-seed.json");
        var previous = System.Text.Encoding.UTF8.GetBytes("previous seed\r\n");
        await File.WriteAllBytesAsync(seedPath, previous);

        var exception = await Record.ExceptionAsync(() => orchestrator.ExportIndexToFileAsync(seedPath, null!));

        Assert.Equal(previous, await File.ReadAllBytesAsync(seedPath));
        var argumentException = Assert.IsType<ArgumentNullException>(exception);
        Assert.Equal("exportRows", argumentException.ParamName);
    }

    [Fact]
    public async Task ExportIndexToFileAsync_WritesExactlySuppliedRows()
    {
        var orchestrator = CreateOrchestrator(_indexStore);
        await SeedApprovedAndPendingRows(_indexStore, 2, 1);
        IReadOnlyList<ContentIndexExportRow> rows = [ContentIndexExportRow.From(BuildRow("supplied-only", "approved"))];
        var seedPath = Path.Combine(_tempDir, "supplied", "index-seed.json");

        var result = await orchestrator.ExportIndexToFileAsync(seedPath, rows);

        Assert.True(result.Success, result.Message);
        Assert.Equal(rows, result.Rows);
        Assert.Equal(1, result.RowCount);
        var saved = JsonSerializer.Deserialize<ContentIndexExportRow[]>(await File.ReadAllTextAsync(seedPath),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        Assert.Equal(rows[0].ArtifactPath, Assert.Single(saved!).ArtifactPath);
    }

    [Fact]
    public async Task ExportIndexToFileAsync_WritesLfOnly()
    {
        var orchestrator = CreateOrchestrator(_indexStore);
        await SeedApprovedAndPendingRows(_indexStore, 2, 1);

        var seedPath = Path.Combine(_tempDir, "seed", "index-seed.json");
        Directory.CreateDirectory(Path.GetDirectoryName(seedPath)!);
        await File.WriteAllTextAsync(seedPath, "previous seed");
        var result = await orchestrator.ExportIndexToFileAsync(seedPath, await orchestrator.GetApprovedExportRowsAsync());

        Assert.True(result.Success, result.Message ?? "export failed");
        var bytes = await File.ReadAllBytesAsync(seedPath);
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(seedPath)!));
        Assert.DoesNotContain("previous seed", await File.ReadAllTextAsync(seedPath));
        Assert.DoesNotContain((byte)0x0D, bytes); // no CR byte anywhere
        Assert.Equal((byte)0x0A, bytes[^1]);       // ends with exactly one LF
    }

    [Fact]
    public async Task ExportIndexToFileAsync_ReplacementFails_RemovesTemporarySeed()
    {
        var orchestrator = CreateOrchestrator(_indexStore);
        var folder = Path.Combine(_tempDir, "replacement-failure");
        var seedPath = Path.Combine(folder, "index-seed.json");
        Directory.CreateDirectory(seedPath);

        var result = await orchestrator.ExportIndexToFileAsync(seedPath, await orchestrator.GetApprovedExportRowsAsync());

        Assert.False(result.Success);
        Assert.True(Directory.Exists(seedPath));
        Assert.Empty(Directory.GetFiles(folder));
    }

    [Fact]
    public async Task ExportIndexToFileAsync_PartialWriteFails_PreservesPreviousSeed()
    {
        const string failure = "Injected partial write failure";
        var orchestrator = CreateOrchestrator(_indexStore, async (path, contents, cancellationToken) =>
        {
            await File.WriteAllTextAsync(path, contents[..(contents.Length / 2)], cancellationToken);
            throw new IOException(failure);
        });
        await SeedApprovedAndPendingRows(_indexStore, 2, 1);
        var folder = Path.Combine(_tempDir, "partial-write-failure");
        Directory.CreateDirectory(folder);
        var seedPath = Path.Combine(folder, "index-seed.json");
        byte[] previousSeed = [0xEF, 0xBB, 0xBF, 0x5B, 0x5D, 0x0A];
        await File.WriteAllBytesAsync(seedPath, previousSeed);

        var result = await orchestrator.ExportIndexToFileAsync(seedPath, await orchestrator.GetApprovedExportRowsAsync());

        Assert.False(result.Success);
        Assert.Equal(failure, result.Message);
        Assert.Equal(previousSeed, await File.ReadAllBytesAsync(seedPath));
        Assert.Empty(Directory.GetFiles(folder, "*.tmp"));
    }

    [Fact]
    public async Task ExportIndexToFileAsync_ApprovedOnly()
    {
        var orchestrator = CreateOrchestrator(_indexStore);
        await SeedApprovedAndPendingRows(_indexStore, 2, 1);

        var seedPath = Path.Combine(_tempDir, "seed2", "index-seed.json");
        var result = await orchestrator.ExportIndexToFileAsync(seedPath, await orchestrator.GetApprovedExportRowsAsync());

        Assert.True(result.Success, result.Message ?? "export failed");
        Assert.Equal(2, result.RowCount);

        var body = await File.ReadAllTextAsync(seedPath);
        Assert.Contains("approved-video-0", body);
        Assert.Contains("approved-video-1", body);
        Assert.DoesNotContain("pending-video-0", body);
    }

    [Fact]
    public async Task ExportIndexToFileAsync_ExcludesSuppressedCreator()
    {
        var suppressionStore = new CreatorSuppressionStore(RelationalDatabaseConnection.FromSqlitePath(_dbPath));
        await suppressionStore.SuppressAsync("suppressed-creator", Array.Empty<string>(), "request", DateTimeOffset.UtcNow, null);
        var store = new ContentSiteIndexStore(_dbPath, suppressionStore);
        var orchestrator = CreateOrchestrator(store);
        var suppressed = BuildRow("suppressed-video", "approved") with { Source = "suppressed-creator" };
        var control = BuildRow("control-video", "approved") with { Source = "control-creator" };
        await store.UpsertRowAsync(suppressed);
        await store.UpsertRowAsync(control);
        await store.SetApprovalStatusAsync(ContentSourceType.Youtube, "suppressed-video", "approved");
        await store.SetApprovalStatusAsync(ContentSourceType.Youtube, "control-video", "approved");

        var seedPath = Path.Combine(_tempDir, "suppression", "index-seed.json");
        var result = await orchestrator.ExportIndexToFileAsync(seedPath, await orchestrator.GetApprovedExportRowsAsync());
        var body = await File.ReadAllTextAsync(seedPath);

        Assert.True(result.Success, result.Message ?? "export failed");
        Assert.Contains("control-video", body);
        Assert.DoesNotContain("suppressed-video", body);
    }

    [Fact]
    public async Task ExportIndexToFileAsync_ByteShapeMatchesCliSerializer()
    {
        var orchestrator = CreateOrchestrator(_indexStore);
        // Seed exactly the rows we will compare against the CLI golden serializer
        var rows = await SeedApprovedRows(_indexStore, 2);

        var seedPath = Path.Combine(_tempDir, "seed3", "index-seed.json");
        var result = await orchestrator.ExportIndexToFileAsync(seedPath, await orchestrator.GetApprovedExportRowsAsync());

        Assert.True(result.Success, result.Message ?? "export failed");
        var fileBody = await File.ReadAllTextAsync(seedPath);

        // Reproduce the CLI byte-shape inline:
        // ContentKbCommandRunners.SerializeContentIndexExportRows
        var json = JsonSerializer.Serialize(
            rows,
            new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                WriteIndented = true,
            });
        var expectedBody = json.Replace("\r\n", "\n") + "\n";

        Assert.Equal(expectedBody, fileBody);
    }

    // -------------------------------------------------------------------------
    // Helpers
    // -------------------------------------------------------------------------

    private static ContentKbOrchestrator CreateOrchestrator(IContentSiteIndexStore indexStore, Func<string, string, CancellationToken, Task>? writeTextAsync = null)
        => writeTextAsync is null
            ? new ContentKbOrchestrator(
                new ThrowingContentSourceStore(),
                new ThrowingContentVideoStore(),
                indexStore,
                new ThrowingBlockedVideoStore(),
                new ThrowingContentHarvestRunStore(),
                new ThrowingLlmSpendLedger(),
                new ThrowingWhisperSpendLedger(),
                new ThrowingLlmDistillationService(),
                new ThrowingYouTubeChannelVideoLister(),
                new ThrowingTranscriptSource(),
                new ThrowingFfmpegAudioChunker(),
                () => DateTimeOffset.Parse("2026-06-16T00:00:00Z"),
                new ContentKbOrchestratorOptions
                {
                    ArtifactRoot = Path.Combine(Path.GetTempPath(), "deckflow-seed-write-art"),
                })
            : new ContentKbOrchestrator(
                new ThrowingContentSourceStore(),
                new ThrowingContentVideoStore(),
                indexStore,
                new ThrowingBlockedVideoStore(),
                new ThrowingContentHarvestRunStore(),
                new ThrowingLlmSpendLedger(),
                new ThrowingWhisperSpendLedger(),
                new ThrowingLlmDistillationService(),
                new ThrowingYouTubeChannelVideoLister(),
                new ThrowingTranscriptSource(),
                new ThrowingFfmpegAudioChunker(),
                () => DateTimeOffset.Parse("2026-06-16T00:00:00Z"),
                new ContentKbOrchestratorOptions
                {
                    ArtifactRoot = Path.Combine(Path.GetTempPath(), "deckflow-seed-write-art"),
                },
                logger: null,
                writeTextAsync: writeTextAsync);

    private static async Task SeedApprovedAndPendingRows(
        ContentSiteIndexStore store,
        int approvedCount,
        int pendingCount)
    {
        await store.EnsureSchemaAsync();
        for (var i = 0; i < approvedCount; i++)
        {
            var row = BuildRow($"approved-video-{i}", approvalStatus: "approved");
            await store.UpsertRowAsync(row);
            // UpsertRowAsync defaults approval_status to 'pending'; approval is a separate
            // admin action (Phase 43), so mark the row approved via the dedicated mutation.
            await store.SetApprovalStatusAsync(ContentSourceType.Youtube, row.YoutubeVideoId!, "approved");
        }

        for (var i = 0; i < pendingCount; i++)
        {
            var row = BuildRow($"pending-video-{i}", approvalStatus: "pending");
            await store.UpsertRowAsync(row);
        }
    }

    private static async Task<IReadOnlyList<ContentIndexExportRow>> SeedApprovedRows(
        ContentSiteIndexStore store,
        int count)
    {
        await store.EnsureSchemaAsync();
        var rows = new List<ContentIndexExportRow>();
        for (var i = 0; i < count; i++)
        {
            var row = BuildRow($"approved-video-{i}", approvalStatus: "approved");
            await store.UpsertRowAsync(row);
            // UpsertRowAsync defaults approval_status to 'pending'; approval is a separate
            // admin action (Phase 43), so mark the row approved via the dedicated mutation.
            await store.SetApprovalStatusAsync(ContentSourceType.Youtube, row.YoutubeVideoId!, "approved");
            rows.Add(ContentIndexExportRow.From(row));
        }

        return rows;
    }

    private static ContentSiteIndexRow BuildRow(string videoId, string approvalStatus)
        => new()
        {
            Id = 0,
            YoutubeVideoId = videoId,
            RssGuid = null,
            Source = "test-source",
            Title = $"Title for {videoId}",
            VideoUrl = $"https://youtube.com/watch?v={videoId}",
            ArtifactPath = $"content-kb/test-source/{videoId}.md",
            PublishedUtc = null,
            IndexedUtc = DateTimeOffset.Parse("2026-06-16T00:00:00Z"),
            ArchetypeTags = [],
            BracketTags = [],
            CardCategoryTags = [],
            ApprovalStatus = approvalStatus,
        };
}
