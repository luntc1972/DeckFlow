using DeckFlow.Core.Content;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Orchestration;
using DeckFlow.Studio.Services;
using DeckFlow.Studio.ViewModels;

namespace DeckFlow.Studio.Tests;

/// <summary>Tests private-root export behavior without a product repository.</summary>
public sealed class PublishCoordinatorTests
{
    private sealed class NoOpProgress : IOrchestratorProgress
    {
        public void Report(string message)
        {
        }
    }

    private static readonly DateTimeOffset IndexedAt = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    private static PublishCoordinator Build(
        IPrivateKbRootProvider provider,
        FakeContentKbOrchestrator orchestrator,
        FakeContentSiteIndexStore? store = null,
        CreatorSuppressionRowFilter? filter = null,
        Microsoft.Extensions.Logging.ILogger<PublishCoordinator>? logger = null,
        StringComparison? prunePathComparison = null)
        => new(
            provider,
            orchestrator,
            store ?? new FakeContentSiteIndexStore(),
            new ContentKbOrchestratorOptions { ArtifactRoot = Path.Combine(Path.GetTempPath(), "content-kb") },
            new PublishStateDeriver(),
            filter ?? new CreatorSuppressionRowFilter(new FakeCreatorSuppressionStore(), new FakeCreatorIdentityResolver()),
            TimeProvider.System,
            logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<PublishCoordinator>.Instance)
        {
            PrunePathComparison = prunePathComparison ?? PrivateKbRoot.PathComparison,
        };

    private static ContentSiteIndexRow ApprovedYoutube(long id, string videoId, bool pushed = false, bool visible = false)
        => new()
        {
            Id = id,
            Source = "test-channel",
            Title = $"Video {id}",
            VideoUrl = $"https://youtu.be/{videoId}",
            ArtifactPath = $"content-kb/test-channel/{videoId}.md",
            IndexedUtc = IndexedAt,
            ApprovalStatus = "approved",
            ArchetypeTags = Array.Empty<string>(),
            BracketTags = Array.Empty<string>(),
            CardCategoryTags = Array.Empty<string>(),
            YoutubeVideoId = videoId,
            PushedToProdUtc = pushed ? IndexedAt : null,
            IsVisible = visible,
        };

    [Fact]
    public async Task PrivateRootExport_ApprovalChangesDuringPublish_CopiesAndSeedsOneSnapshot()
    {
        var root = Path.Combine(Path.GetTempPath(), "deckflow-snapshot-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var first = ContentIndexExportRow.From(ApprovedYoutube(1, "first"));
            var later = ContentIndexExportRow.From(ApprovedYoutube(2, "later"));
            var orchestrator = new FakeContentKbOrchestrator
            {
                ApprovedRowsOnRead = read => read == 1 ? [first] : [first, later],
            };
            var coordinator = Build(new StudioPrivateKbRootProvider(root, null), orchestrator);

            var result = await coordinator.ExportToPrivateRootAsync(Path.GetTempPath(), new NoOpProgress(), CancellationToken.None);

            Assert.Equal(PublishExportStatus.Success, result.Status);
            Assert.Equal(Assert.Single(orchestrator.CopyArtifactsCalls), orchestrator.SeedRows.Select(row => row.ArtifactPath));
            Assert.Equal(1, orchestrator.ApprovedRowReadCount);
            Assert.Equal(first, Assert.Single(orchestrator.SeedRows));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task PrivateRootExport_UnsetRoot_ThrowsNamedConfigurationErrorWithoutWriting()
    {
        var orchestrator = new FakeContentKbOrchestrator();
        var coordinator = Build(new StudioPrivateKbRootProvider(null, null), orchestrator);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => coordinator.ExportToPrivateRootAsync(
            Path.GetTempPath(), new NoOpProgress(), CancellationToken.None));

        Assert.Contains("DECKFLOW_KB_ROOT", exception.Message, StringComparison.Ordinal);
        Assert.Empty(orchestrator.ExportToFilePaths);
        Assert.Empty(orchestrator.CopyArtifactsCalls);
    }

    [Fact]
    public async Task PrivateRootExport_ValidRoot_WritesSeedAndApprovedBodiesWithoutGit()
    {
        var root = Path.Combine(Path.GetTempPath(), "deckflow-private-root-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var exported = ApprovedYoutube(1, "abc123");
            var orchestrator = new FakeContentKbOrchestrator
            {
                CannedExportResult = new ContentIndexExportResult { Success = true, Rows = [ContentIndexExportRow.From(exported)] },
            };
            var store = new FakeContentSiteIndexStore();
            store.Rows.Add(exported);
            store.Rows.Add(ApprovedYoutube(2, "unexported"));
            var coordinator = Build(new StudioPrivateKbRootProvider(null, root), orchestrator, store);

            var result = await coordinator.ExportToPrivateRootAsync(Path.GetTempPath(), new NoOpProgress(), CancellationToken.None);

            Assert.Equal(PublishExportStatus.Success, result.Status);
            Assert.Equal(Path.Combine(root, "content-kb", "seed", "index-seed.json"), Assert.Single(orchestrator.ExportToFilePaths));
            Assert.Single(orchestrator.CopyArtifactsCalls);
            var stamp = Assert.Single(store.StampCalls);
            Assert.Equal((ContentSourceType.Youtube, "abc123"), Assert.Single(stamp.Keys));
            Assert.True(result.PublishStateRecorded);
            Assert.Contains((PublishState.Published, 1), (await coordinator.LoadInitDataAsync(CancellationToken.None)).StateSummary);
            Assert.Contains(exported.ArtifactPath, result.WrittenPaths);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task LoadInitDataAsync_GroupsApprovedRowsAndResolvesDataRoot()
    {
        var store = new FakeContentSiteIndexStore();
        store.Rows.Add(ApprovedYoutube(1, "first"));
        store.Rows.Add(ApprovedYoutube(2, "second", pushed: true, visible: true));
        var coordinator = Build(new StudioPrivateKbRootProvider(null, null), new FakeContentKbOrchestrator(), store);

        var init = await coordinator.LoadInitDataAsync(CancellationToken.None);

        Assert.Equal(2, init.ApprovedCount);
        Assert.Equal(Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar), init.DataRoot.TrimEnd(Path.DirectorySeparatorChar));
        Assert.Equal(2, init.StateSummary.Sum(summary => summary.Count));
        Assert.Equal(2, init.StateSummary.Count);
    }

    [Fact]
    public async Task PrivateRootExport_SeedExportFails_ReturnsSeedExportFailure()
    {
        var root = CreatePrivateRoot();
        try
        {
            var orchestrator = new FakeContentKbOrchestrator
            {
                CannedExportResult = new ContentIndexExportResult { Success = false, Message = "disk full" },
            };
            var store = new FakeContentSiteIndexStore();
            var coordinator = Build(new StudioPrivateKbRootProvider(null, root), orchestrator, store);

            var result = await coordinator.ExportToPrivateRootAsync(Path.GetTempPath(), new NoOpProgress(), CancellationToken.None);

            Assert.Equal(PublishExportStatus.SeedExportFailed, result.Status);
            Assert.Empty(store.StampCalls);
            Assert.Equal("disk full", result.SeedExportMessage);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task PrivateRootExport_ApprovedRowReadThrows_ReturnsArtifactCopyFailureWithoutExportingSeed()
    {
        var root = CreatePrivateRoot();
        try
        {
            var orchestrator = new FakeContentKbOrchestrator
            {
                ThrowOnApprovedRowRead = new IOException("index read failed"),
            };
            var store = new FakeContentSiteIndexStore();
            var coordinator = Build(new StudioPrivateKbRootProvider(null, root), orchestrator, store);

            var result = await coordinator.ExportToPrivateRootAsync(Path.GetTempPath(), new NoOpProgress(), CancellationToken.None);

            Assert.Equal(PublishExportStatus.ArtifactCopyFailed, result.Status);
            Assert.Equal(string.Empty, result.FailedArtifactPath);
            Assert.Equal(1, orchestrator.ApprovedRowReadCount);
            Assert.Empty(orchestrator.ExportToFilePaths);
            Assert.Empty(orchestrator.CopyArtifactsCalls);
            Assert.Empty(store.StampCalls);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task PrivateRootExport_ArtifactCopyThrows_ReturnsArtifactCopyFailure()
    {
        var root = CreatePrivateRoot();
        try
        {
            var orchestrator = new FakeContentKbOrchestrator { ThrowOnCopy = new IOException("artifact missing") };
            var store = new FakeContentSiteIndexStore();
            var coordinator = Build(new StudioPrivateKbRootProvider(null, root), orchestrator, store);

            var result = await coordinator.ExportToPrivateRootAsync(Path.GetTempPath(), new NoOpProgress(), CancellationToken.None);

            Assert.Equal(PublishExportStatus.ArtifactCopyFailed, result.Status);
            Assert.Empty(store.StampCalls);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task PrivateRootExport_StampFails_ReturnsSuccessAndLogsError()
    {
        var root = CreatePrivateRoot();
        try
        {
            var store = new FakeContentSiteIndexStore { ThrowOnStamp = new IOException("stamp failed") };
            var logger = new DeckFlow.Studio.Tests.ViewModels.CreatorProfileCoordinatorTests.LevelLogger<PublishCoordinator>();
            var coordinator = Build(new StudioPrivateKbRootProvider(null, root), new FakeContentKbOrchestrator(), store, logger: logger);
            var result = await coordinator.ExportToPrivateRootAsync(Path.GetTempPath(), new NoOpProgress(), CancellationToken.None);
            Assert.Equal(PublishExportStatus.Success, result.Status);
            Assert.False(result.PublishStateRecorded);
            Assert.NotEmpty(result.WrittenPaths);
            Assert.Contains(Microsoft.Extensions.Logging.LogLevel.Error, logger.Levels);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task PrivateRootExport_StampCancelled_ReturnsSuccessWithoutRecordedState()
    {
        var root = CreatePrivateRoot();
        try
        {
            var store = new FakeContentSiteIndexStore { ThrowOnStamp = new OperationCanceledException() };
            var coordinator = Build(new StudioPrivateKbRootProvider(null, root), new FakeContentKbOrchestrator(), store);

            var result = await coordinator.ExportToPrivateRootAsync(Path.GetTempPath(), new NoOpProgress(), CancellationToken.None);
            Assert.Equal(PublishExportStatus.Success, result.Status);
            Assert.False(result.PublishStateRecorded);
            Assert.Equal(0, result.PrunedCount);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task PrivateRootExport_CopyCancelled_PropagatesCancellation()
    {
        var root = CreatePrivateRoot();
        try
        {
            var orchestrator = new FakeContentKbOrchestrator { ThrowOnCopy = new OperationCanceledException() };
            var coordinator = Build(new StudioPrivateKbRootProvider(null, root), orchestrator);

            await Assert.ThrowsAsync<OperationCanceledException>(() =>
                coordinator.ExportToPrivateRootAsync(Path.GetTempPath(), new NoOpProgress(), CancellationToken.None));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task PrivateRootExport_SuppressedCreatorIsExcludedWhileControlIsExported()
    {
        var root = CreatePrivateRoot();
        try
        {
            var store = new FakeContentSiteIndexStore();
            store.Rows.Add(ApprovedYoutube(1, "blocked") with { Source = "blocked-creator" });
            store.Rows.Add(ApprovedYoutube(2, "control") with { Source = "allowed-creator" });
            var suppressed = new FakeCreatorSuppressionStore();
            suppressed.Suppressed.Add("blocked-creator");
            var orchestrator = new FakeContentKbOrchestrator();
            var coordinator = Build(
                new StudioPrivateKbRootProvider(null, root),
                orchestrator,
                store,
                new CreatorSuppressionRowFilter(suppressed, new FakeCreatorIdentityResolver()));

            var init = await coordinator.LoadInitDataAsync(CancellationToken.None);
            var result = await coordinator.ExportToPrivateRootAsync(init.DataRoot, new NoOpProgress(), CancellationToken.None);

            Assert.Equal(1, init.ApprovedCount);
            Assert.Equal(PublishExportStatus.Success, result.Status);
            Assert.Single(orchestrator.ExportToFilePaths);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task LoadInitDataAsync_ThrowingSuppressionStore_RefusesLoadAfterReadableStoreSucceeds()
    {
        var store = new FakeContentSiteIndexStore();
        store.Rows.Add(ApprovedYoutube(1, "control"));
        var provider = new StudioPrivateKbRootProvider(null, null);

        Assert.Equal(1, (await Build(provider, new FakeContentKbOrchestrator(), store).LoadInitDataAsync(CancellationToken.None)).ApprovedCount);
        var coordinator = Build(
            provider,
            new FakeContentKbOrchestrator(),
            store,
            new CreatorSuppressionRowFilter(new ThrowingCreatorSuppressionStore(), new FakeCreatorIdentityResolver()));

        await Assert.ThrowsAsync<InvalidOperationException>(() => coordinator.LoadInitDataAsync(CancellationToken.None));
    }

    [Theory]
    [InlineData("success")]
    [InlineData("copy")]
    [InlineData("seed")]
    [InlineData("stamp")]
    [InlineData("cancel")]
    public async Task PrivateRootExport_PrunesOnlyAfterSuccessfulExport(string outcome)
    {
        var root = CreatePrivateRoot();
        try
        {
            var exported = ApprovedYoutube(1, "abc123");
            var referenced = Path.Combine(root, exported.ArtifactPath);
            var stale = Path.Combine(root, "content-kb", "old", "stale.md");
            var sibling = Path.Combine(root, "content-kb-other", "outside.md");
            var seed = Path.Combine(root, "content-kb", "seed", "index-seed.json");
            foreach (var path in new[] { referenced, stale, sibling, seed })
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, "existing");
            }

            var orchestrator = new FakeContentKbOrchestrator
            {
                CannedExportResult = new ContentIndexExportResult
                {
                    Success = outcome != "seed",
                    Rows = [ContentIndexExportRow.From(exported)],
                },
                ThrowOnCopy = outcome == "copy" ? new IOException("copy failed") : null,
            };
            var store = new FakeContentSiteIndexStore
            {
                ThrowOnStamp = outcome == "cancel" ? new OperationCanceledException()
                    : outcome == "stamp" ? new IOException("stamp failed") : null,
            };
            var coordinator = Build(new StudioPrivateKbRootProvider(null, root), orchestrator, store);
            var result = await coordinator.ExportToPrivateRootAsync(Path.GetTempPath(), new NoOpProgress(), CancellationToken.None);
            Assert.Equal(outcome == "success" ? 1 : 0, result.PrunedCount);

            Assert.Equal(outcome != "success", File.Exists(stale));
            Assert.True(File.Exists(referenced));
            Assert.True(File.Exists(sibling));
            Assert.True(File.Exists(seed));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task PrivateRootExport_ApprovedArtifactDiffersOnlyInCase_DoesNotPruneBody()
    {
        var root = CreatePrivateRoot();
        try
        {
            var exported = ApprovedYoutube(1, "abc123");
            var body = Path.Combine(root, "content-kb", "test-channel", "ABC123.md");
            var stale = Path.Combine(root, "content-kb", "test-channel", "stale.md");
            Directory.CreateDirectory(Path.GetDirectoryName(body)!);
            File.WriteAllText(body, "approved body");
            File.WriteAllText(stale, "stale body");
            var orchestrator = new FakeContentKbOrchestrator
            {
                CannedExportResult = new ContentIndexExportResult
                {
                    Success = true,
                    Rows = [ContentIndexExportRow.From(exported)],
                },
            };
            var coordinator = Build(new StudioPrivateKbRootProvider(null, root), orchestrator,
                prunePathComparison: StringComparison.OrdinalIgnoreCase);

            var result = await coordinator.ExportToPrivateRootAsync(Path.GetTempPath(), new NoOpProgress(), CancellationToken.None);

            Assert.Equal(PublishExportStatus.Success, result.Status);
            Assert.Equal(1, result.PrunedCount);
            Assert.False(File.Exists(stale));
            Assert.True(File.Exists(body));
            Assert.Equal("approved body", File.ReadAllText(body));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task PrivateRootExport_DeleteFails_ReturnsSuccess(int failOnAttempt)
    {
        var root = CreatePrivateRoot();
        try
        {
            var stale = Path.Combine(root, "content-kb", "old", "stale.md");
            Directory.CreateDirectory(Path.GetDirectoryName(stale)!);
            File.WriteAllText(stale, "existing");
            File.WriteAllText(Path.Combine(Path.GetDirectoryName(stale)!, "another.md"), "existing");
            var store = new FakeContentSiteIndexStore();
            var logger = new DeckFlow.Studio.Tests.ViewModels.CreatorProfileCoordinatorTests.LevelLogger<PublishCoordinator>();
            var coordinator = Build(new StudioPrivateKbRootProvider(null, root), new FakeContentKbOrchestrator(), store, logger: logger);
            var attempted = 0;
            coordinator.DeleteStaleBody = path =>
            {
                if (++attempted == failOnAttempt)
                {
                    throw new IOException("locked");
                }

                File.Delete(path);
            };

            var result = await coordinator.ExportToPrivateRootAsync(Path.GetTempPath(), new NoOpProgress(), CancellationToken.None);

            Assert.Equal(PublishExportStatus.Success, result.Status);
            Assert.True(result.PublishStateRecorded);
            Assert.True(result.PruneFailed);
            Assert.Equal(failOnAttempt - 1, result.PrunedCount);
            Assert.Equal(3 - failOnAttempt, Directory.GetFiles(Path.GetDirectoryName(stale)!).Length);
            Assert.Contains(Microsoft.Extensions.Logging.LogLevel.Warning, logger.Levels);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PrivateRootExport_CancelledAfterSeed_ReturnsSuccessWithoutPruning(bool afterStamp)
    {
        var root = CreatePrivateRoot();
        try
        {
            var stale = Path.Combine(root, "content-kb", "old", "stale.md");
            Directory.CreateDirectory(Path.GetDirectoryName(stale)!);
            File.WriteAllText(stale, "existing");
            using var cancellation = new CancellationTokenSource();
            var store = new FakeContentSiteIndexStore
            {
                AfterStamp = afterStamp ? cancellation.Cancel : null,
                ThrowOnStamp = afterStamp ? null : new OperationCanceledException(cancellation.Token),
            };
            var orchestrator = new FakeContentKbOrchestrator
            {
                AfterExport = afterStamp ? null : cancellation.Cancel,
            };
            var coordinator = Build(new StudioPrivateKbRootProvider(null, root), orchestrator, store);

            var result = await coordinator.ExportToPrivateRootAsync(Path.GetTempPath(), new NoOpProgress(), cancellation.Token);

            Assert.Equal(PublishExportStatus.Success, result.Status);
            Assert.Equal(afterStamp, result.PublishStateRecorded);
            Assert.Equal(0, result.PrunedCount);
            Assert.False(result.PruneFailed);
            Assert.True(File.Exists(stale));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static string CreatePrivateRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "deckflow-private-root-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }
}
