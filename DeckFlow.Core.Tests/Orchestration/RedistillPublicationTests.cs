using System.Data.Common;
using System.Text.Json;
using Dapper;
using DeckFlow.Core.Content;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Orchestration;
using DeckFlow.Core.Storage;
using Microsoft.Data.Sqlite;

namespace DeckFlow.Core.Tests;

/// <summary>Exercises targeted publication against real SQLite stores and artifact files.</summary>
public sealed class RedistillPublicationTests : IDisposable
{
    private const string Key = "published";
    private const string Url = "https://www.youtube.com/watch?v=published";
    private const string Slug = "youtube";
    private static readonly DateTimeOffset ExportedUtc = DateTimeOffset.Parse("2026-06-16T00:00:00Z");
    private readonly string _root = Directory.CreateTempSubdirectory("deckflow-redistill-").FullName;

    private string DatabasePath => Path.Combine(_root, "content.db");
    private string ArtifactRoot => Path.Combine(_root, "artifacts");
    private string ArtifactPath => Path.Combine(ArtifactRoot, Slug, $"{Key}.md");
    private string PromptPath => Path.Combine(ArtifactRoot, Slug, $"{Key}.prompt.md");

    /// <summary>Verifies that each failed publication step preserves the complete previous revision.</summary>
    [Theory]
    [InlineData("index")]
    [InlineData("children")]
    [InlineData("status")]
    [InlineData("artifact")]
    [InlineData("prompt")]
    [InlineData("commit")]
    [InlineData("commit-without-prompt")]
    public async Task DistillAsync_PublicationStepFails_RestoresPreviousRevision(string step)
    {
        var (orchestrator, _, _) = await SeedAsync();
        var trigger = step switch
        {
            "index" => "BEFORE INSERT ON content_site_index",
            "children" => "BEFORE INSERT ON content_clips",
            "status" => "BEFORE UPDATE OF status ON content_distill_status",
            _ => null,
        };
        if (trigger is not null)
        {
            await ExecuteAsync($"""
                CREATE TRIGGER fail_publication {trigger}
                BEGIN
                    SELECT RAISE(ABORT, 'simulated publication failure');
                END;
                """);
        }

        // Why: A directory at either destination blocks replacement on both platforms.
        if (step is "artifact" or "prompt")
        {
            var blockedPath = step == "artifact" ? ArtifactPath : PromptPath;
            File.Delete(blockedPath);
            Directory.CreateDirectory(blockedPath);
        }

        // Why: A deferred constraint fails only after both staged files have been installed.
        if (step == "commit-without-prompt")
        {
            File.Delete(PromptPath);
        }

        if (step is "commit" or "commit-without-prompt")
        {
            await ExecuteAsync("""
                CREATE TABLE fail_commit (
                    id INTEGER PRIMARY KEY,
                    parent_id INTEGER REFERENCES fail_commit(id) DEFERRABLE INITIALLY DEFERRED);
                CREATE TRIGGER defer_publication_failure AFTER UPDATE OF status ON content_distill_status
                BEGIN
                    INSERT INTO fail_commit (id, parent_id) VALUES (1, 2);
                END;
                """);
        }

        var before = await ReadSnapshotAsync();
        var result = await orchestrator.DistillAsync(
            limit: 1, dryRun: false, isSubscriptionProvider: true, redistill: true, videoIds: [Key]);

        Assert.True(result.Success);
        Assert.Equal(1, result.DistillFailed);
        Assert.Equal(0, result.VideosDistilled);
        Assert.Equal(Key, Assert.Single(result.FailedVideoIds));
        await AssertSnapshotAsync(before);
    }

    /// <summary>Verifies cancellation after earlier database writes rolls back the publication.</summary>
    [Fact]
    public async Task DistillAsync_PublicationCancelled_RestoresPreviousRevision()
    {
        using var cancellation = new CancellationTokenSource();
        var database = RelationalDatabaseConnection.FromSqlitePath(DatabasePath);
        var (orchestrator, _, _) = await SeedAsync(publicationConnectionFactory: async token =>
        {
            var connection = (SqliteConnection)await database.OpenConnectionAsync(token);
            connection.CreateFunction("cancel_publication", () =>
            {
                cancellation.Cancel();
                return 0;
            });
            return connection;
        });
        await ExecuteAsync("""
            CREATE TRIGGER cancel_publication AFTER UPDATE OF status ON content_distill_status
            BEGIN
                SELECT cancel_publication();
            END;
            """);

        var before = await ReadSnapshotAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => orchestrator.DistillAsync(
            limit: 1, dryRun: false, isSubscriptionProvider: true, redistill: true, videoIds: [Key],
            cancellationToken: cancellation.Token));

        Assert.True(cancellation.IsCancellationRequested);
        await AssertSnapshotAsync(before);
    }

    /// <summary>Verifies that a failed restore leaves a backup and preserves the publication error.</summary>
    [Fact]
    public async Task PublishRevisionAsync_RestoreFails_LeavesPreviousBytesInReportedBackup()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(ArtifactPath)!);
        byte[] previousBytes = [0xEF, 0xBB, 0xBF, 0x61, 0x0D, 0x0A];
        await File.WriteAllBytesAsync(ArtifactPath, previousBytes);
        var publicationFailure = new InvalidOperationException("Commit failed.");
        var failures = new List<string>();

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ContentArtifactWriter.PublishRevisionAsync(ArtifactRoot, Slug, Key, "New notes\n", null,
                () =>
                {
                    // Why: A directory at the destination blocks the restore move on Windows and Linux.
                    File.Delete(ArtifactPath);
                    Directory.CreateDirectory(ArtifactPath);
                    return Task.FromException(publicationFailure);
                },
                (_, step) => failures.Add(step), CancellationToken.None));

        Assert.Same(publicationFailure, thrown);
        var backup = Assert.Single(Directory.GetFiles(Path.GetDirectoryName(ArtifactPath)!));
        Assert.Matches(@"^published\.md\.redistill-[0-9a-f]{32}\.bak$", Path.GetFileName(backup));
        Assert.Equal(previousBytes, await File.ReadAllBytesAsync(backup));
        Assert.Contains(backup, Assert.Single(failures));
    }

    /// <summary>Verifies cancellation after file installation rolls back files and database rows.</summary>
    [Fact]
    public async Task PublishRedistillAsync_CancelledAfterFileInstall_RestoresPreviousRevision()
    {
        using var cancellation = new CancellationTokenSource();
        var videos = new ContentVideoStore(DatabasePath);
        var (_, index, videoId) = await SeedAsync(videos);
        await videos.SetDistillStatusAsync(videoId, "failed");
        var row = Assert.IsType<ContentSiteIndexRow>(await index.GetByNaturalKeyAsync(ContentSourceType.Youtube, Key));
        var before = await ReadSnapshotAsync();
        const string artifact = "New notes\n";
        const string prompt = "New prompt\n";

        var publisher = new ContentRevisionPublisher(videos, index);
        var thrown = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => publisher.PublishRedistillAsync(
            videoId, row with { Title = "New title", BodySha256 = ContentSiteIndexContentSignature.ComputeBodySha256(artifact) },
            "New summary", [(42, "New clip", 0)], new Dictionary<string, IReadOnlyList<string>>
            {
                [ContentTagDimension.Bracket] = ["Core"],
            },
            commit => ContentArtifactWriter.PublishRevisionAsync(ArtifactRoot, Slug, Key, artifact, prompt,
                async () =>
                {
                    Assert.Equal(artifact, await File.ReadAllTextAsync(ArtifactPath));
                    Assert.Equal(prompt, await File.ReadAllTextAsync(PromptPath));
                    // Why: Cancel after the final file move, so only the store's commit guard can observe it.
                    cancellation.Cancel();
                    await commit();
                },
                (_, _) => { }, cancellation.Token),
            (_, _) => { }, cancellation.Token));

        Assert.Equal(cancellation.Token, thrown.CancellationToken);
        await AssertSnapshotAsync(before);
    }

    /// <summary>Verifies successful publication writes the new revision without leaving stages.</summary>
    [Fact]
    public async Task DistillAsync_PublicationSucceeds_ReplacesRevisionAndRemovesStages()
    {
        var (orchestrator, index, _) = await SeedAsync();
        var before = await ReadSnapshotAsync();

        var result = await orchestrator.DistillAsync(
            limit: 1, dryRun: false, isSubscriptionProvider: true, redistill: true, videoIds: [Key]);

        Assert.True(result.Success);
        Assert.Equal(0, result.DistillFailed);
        Assert.Equal(1, result.VideosDistilled);
        var row = Assert.IsType<ContentSiteIndexRow>(await index.GetByNaturalKeyAsync(ContentSourceType.Youtube, Key));
        Assert.Equal("pending", row.ApprovalStatus);
        Assert.Equal(ExportedUtc, row.PushedToProdUtc);
        Assert.True(row.IsVisible);
        Assert.Equal(ContentSiteIndexContentSignature.ComputeBodySha256(await File.ReadAllTextAsync(ArtifactPath)), row.BodySha256);
        var after = await ReadSnapshotAsync();
        Assert.NotEqual(before.Database, after.Database);
        Assert.False(before.Artifact!.SequenceEqual(after.Artifact!));
        Assert.False(before.Prompt!.SequenceEqual(after.Prompt!));
        Assert.Equal(before.Files, after.Files);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        using var connection = OpenableConnection();
        SqliteConnection.ClearPool(connection);
        Directory.Delete(_root, recursive: true);
    }

    private async Task<(ContentKbOrchestrator Orchestrator, ContentSiteIndexStore Index, long VideoId)> SeedAsync(
        ContentVideoStore? videos = null,
        Func<CancellationToken, Task<DbConnection>>? publicationConnectionFactory = null)
    {
        videos ??= new ContentVideoStore(DatabasePath);
        var sources = new ContentSourceStore(DatabasePath);
        var index = new ContentSiteIndexStore(DatabasePath);
        var sourceId = await sources.InsertSourceAsync(Slug, Slug, ContentSourceType.Youtube, "https://www.youtube.com/@test");
        await sources.SetEnabledAsync(sourceId, true);
        var videoId = await videos.InsertVideoAsync(sourceId, Key, null, "Test item", Url,
            publishedUtc: null, transcriptStatus: TranscriptStatus.Captions);
        await videos.InsertTranscriptAsync(videoId, TranscriptStatus.Captions, "A transcript for a Commander deck discussion.");
        await videos.InsertSummaryAsync(videoId, "Old summary");
        await videos.InsertClipAsync(videoId, 12, "Old clip", 0);
        await videos.InsertTagAsync(videoId, ContentTagDimension.Bracket, "Optimized");
        await videos.SetDistillStatusAsync(videoId, "distilled");

        const string oldArtifact = "Old artifact\n";
        ContentArtifactWriter.WriteFile(ArtifactRoot, Slug, Key, oldArtifact);
        ContentArtifactWriter.WritePromptFile(ArtifactRoot, Slug, Key, "Old prompt\n");
        await index.UpsertRowAsync(new ContentSiteIndexRow
        {
            Id = 0,
            Source = Slug,
            Title = "Old title",
            VideoUrl = Url,
            ArtifactPath = ContentArtifactWriter.ComputeRelativeArtifactPath(Slug, Key),
            IndexedUtc = ExportedUtc,
            YoutubeVideoId = Key,
            ArchetypeTags = [],
            BracketTags = ["Optimized"],
            CardCategoryTags = [],
            BodySha256 = ContentSiteIndexContentSignature.ComputeBodySha256(oldArtifact),
            IsEvergreen = true,
        });
        Assert.Equal(1, await index.SetApprovalStatusAsync(ContentSourceType.Youtube, Key, "approved"));
        Assert.Equal(1, await index.MarkExportedAsync([(ContentSourceType.Youtube, Key)], ExportedUtc));

        var publisher = new ContentRevisionPublisher(videos, index, publicationConnectionFactory);
        return (new ContentKbOrchestrator(
            sources, videos, index, publisher, new ThrowingBlockedVideoStore(), new FakeContentHarvestRunStore(),
            new FakeLlmSpendLedger(), new ThrowingWhisperSpendLedger(), new ConfigurableDistillationService(clipCount: 3),
            new ThrowingYouTubeChannelVideoLister(), new ThrowingTranscriptSource(), new ThrowingFfmpegAudioChunker(),
            () => ExportedUtc.AddDays(1), new ContentKbOrchestratorOptions { ArtifactRoot = ArtifactRoot }), index, videoId);
    }

    private SqliteConnection OpenableConnection()
        => (SqliteConnection)RelationalDatabaseConnection.FromSqlitePath(DatabasePath).CreateConnection();

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = OpenableConnection();
        await connection.ExecuteAsync(sql);
    }

    private async Task<PublicationSnapshot> ReadSnapshotAsync()
    {
        await using var connection = OpenableConnection();
        using var rows = await connection.QueryMultipleAsync("""
            SELECT * FROM content_site_index ORDER BY id;
            SELECT * FROM content_videos ORDER BY id;
            SELECT * FROM content_summaries ORDER BY id;
            SELECT * FROM content_clips ORDER BY id;
            SELECT * FROM content_tags ORDER BY id;
            SELECT * FROM content_distill_status ORDER BY video_id;
            """);
        var tables = new List<IDictionary<string, object>[]>();
        for (var i = 0; i < 6; i++)
        {
            tables.Add((await rows.ReadAsync()).Cast<IDictionary<string, object>>().ToArray());
        }

        return new PublicationSnapshot(
            JsonSerializer.Serialize(tables),
            File.Exists(ArtifactPath) ? await File.ReadAllBytesAsync(ArtifactPath) : null,
            File.Exists(PromptPath) ? await File.ReadAllBytesAsync(PromptPath) : null,
            Directory.GetFiles(ArtifactRoot, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).ToArray());
    }

    private async Task AssertSnapshotAsync(PublicationSnapshot before)
    {
        var after = await ReadSnapshotAsync();
        Assert.Equal(before.Database, after.Database);
        Assert.Equal(before.Artifact, after.Artifact);
        Assert.Equal(before.Prompt, after.Prompt);
        Assert.Equal(before.Files, after.Files);
    }

    private sealed record PublicationSnapshot(string Database, byte[]? Artifact, byte[]? Prompt, string[] Files);
}
