using System.Reflection;
using Microsoft.Extensions.Logging;
using DeckFlow.Core.Content;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Orchestration;
using DeckFlow.Studio.Services;
using DeckFlow.Studio.ViewModels;

namespace DeckFlow.Studio.Tests;

public sealed class PublishPrivateRootExportTests
{
    [Fact]
    public async Task ExportToPrivateRootAsync_PrivateRootIsDataRoot_ThrowsConfigErrorAndCopiesNothing()
    {
        var root = Path.Combine(Path.GetTempPath(), "publish-same-root-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var provider = new StudioPrivateKbRootProvider(null, root);
            var orchestrator = new FakeContentKbOrchestrator();
            var store = new FakeContentSiteIndexStore();
            var options = new ContentKbOrchestratorOptions { ArtifactRoot = root };
            var coordinator = CreateCoordinator(provider, orchestrator, store, options, new RecordingLogger());

            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                coordinator.ExportToPrivateRootAsync(root, CancellationToken.None));
            Assert.Contains("DECKFLOW_KB_ROOT", exception.Message, StringComparison.Ordinal);
            Assert.Contains(root, exception.Message, StringComparison.Ordinal);
            Assert.Empty(orchestrator.CopyArtifactsCalls);
            Assert.Empty(store.StampCalls);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ExportToPrivateRootAsync_MissingApprovedBody_ReturnsArtifactCopyFailedAndWritesNothing()
    {
        var root = Path.Combine(Path.GetTempPath(), "publish-failure-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var provider = new StudioPrivateKbRootProvider(null, root);
            var store = new FakeContentSiteIndexStore();
            store.Rows.Add(new ContentSiteIndexRow
            {
                Id = 1,
                Source = "test-creator",
                YoutubeVideoId = "test-video",
                Title = "Test video",
                VideoUrl = "https://example.invalid/video",
                ArtifactPath = "content-kb/test-creator/missing.md",
                ApprovalStatus = "approved",
                ArchetypeTags = Array.Empty<string>(),
                BracketTags = Array.Empty<string>(),
                CardCategoryTags = Array.Empty<string>(),
                IndexedUtc = DateTimeOffset.UtcNow,
            });
            var options = new ContentKbOrchestratorOptions { ArtifactRoot = root };
            var orchestrator = new ContentKbOrchestrator(
                Unused<IContentSourceStore>(), Unused<IContentVideoStore>(), store,
                Unused<IContentRevisionPublisher>(),
                Unused<IBlockedVideoStore>(), Unused<IContentHarvestRunStore>(),
                Unused<ILlmSpendLedger>(), Unused<IWhisperSpendLedger>(), Unused<ILlmDistillationService>(),
                Unused<IYouTubeChannelVideoLister>(), Unused<ITranscriptSource>(), Unused<IFfmpegAudioChunker>(),
                () => DateTimeOffset.UtcNow, options);
            var logger = new RecordingLogger();
            var coordinator = CreateCoordinator(provider, orchestrator, store, options, logger);

            var result = await coordinator.ExportToPrivateRootAsync(Path.Combine(root, "source"), CancellationToken.None);

            Assert.Empty(Directory.EnumerateFileSystemEntries(root));
            Assert.Equal(PublishExportStatus.ArtifactCopyFailed, result.Status);
            Assert.Empty(store.StampCalls);
            const string artifactPath = "content-kb/test-creator/missing.md";
            Assert.Contains(artifactPath, result.FailedArtifactPath);
            Assert.DoesNotContain(root, result.FailedArtifactPath);
            var entry = Assert.Single(logger.Entries);
            Assert.Equal(LogLevel.Error, entry.Level);
            Assert.NotNull(entry.Exception);
            Assert.Contains(entry.Values, value => value.Key == "ArtifactPath" && Equals(value.Value, artifactPath));
            Assert.Contains(entry.Values, value => value.Key == "{OriginalFormat}" &&
                Equals(value.Value, "Could not copy approved content artifact {ArtifactPath} to the private KB root."));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ExportToPrivateRootAsync_ApprovedBodyPresent_CopiesBodyAndWritesNoOtherFile()
    {
        var root = Path.Combine(Path.GetTempPath(), "publish-success-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var dataRoot = Path.Combine(root, "source");
            Directory.CreateDirectory(Path.Combine(dataRoot, "content-kb/test-creator"));
            var body = new byte[] { 65, 13, 10, 66 };
            await File.WriteAllBytesAsync(Path.Combine(dataRoot, "content-kb/test-creator/present.md"), body);
            var privateRoot = Path.Combine(root, "private");
            Directory.CreateDirectory(privateRoot);
            var provider = new StudioPrivateKbRootProvider(null, privateRoot);
            var store = new FakeContentSiteIndexStore();
            store.Rows.Add(new ContentSiteIndexRow
            {
                Id = 1,
                Source = "test-creator",
                YoutubeVideoId = "test-video",
                Title = "Test video",
                VideoUrl = "https://example.invalid/video",
                ArtifactPath = "content-kb/test-creator/present.md",
                ApprovalStatus = "approved",
                ArchetypeTags = Array.Empty<string>(),
                BracketTags = Array.Empty<string>(),
                CardCategoryTags = Array.Empty<string>(),
                IndexedUtc = DateTimeOffset.UtcNow,
            });
            var options = new ContentKbOrchestratorOptions { ArtifactRoot = root };
            var orchestrator = new ContentKbOrchestrator(
                Unused<IContentSourceStore>(), Unused<IContentVideoStore>(), store,
                Unused<IContentRevisionPublisher>(),
                Unused<IBlockedVideoStore>(), Unused<IContentHarvestRunStore>(),
                Unused<ILlmSpendLedger>(), Unused<IWhisperSpendLedger>(), Unused<ILlmDistillationService>(),
                Unused<IYouTubeChannelVideoLister>(), Unused<ITranscriptSource>(), Unused<IFfmpegAudioChunker>(),
                () => DateTimeOffset.UtcNow, options);
            var logger = new RecordingLogger();
            var coordinator = CreateCoordinator(provider, orchestrator, store, options, logger);

            var result = await coordinator.ExportToPrivateRootAsync(dataRoot, CancellationToken.None);

            Assert.Equal(PublishExportStatus.Success, result.Status);
            const string artifactPath = "content-kb/test-creator/present.md";
            Assert.Equal(new[] { artifactPath }, result.WrittenPaths);
            Assert.Equal(new[] { Path.GetFullPath(Path.Combine(privateRoot, artifactPath)) }, Directory.GetFiles(privateRoot, "*", SearchOption.AllDirectories));
            Assert.Equal(body, await File.ReadAllBytesAsync(Path.Combine(privateRoot, artifactPath)));
            Assert.Equal(new[] { (ContentSourceType.Youtube, "test-video") }, Assert.Single(store.StampCalls).Keys);
            Assert.True(result.PublishStateRecorded);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static PublishCoordinator CreateCoordinator(
        IPrivateKbRootProvider provider,
        IContentKbOrchestrator orchestrator,
        IContentSiteIndexStore store,
        ContentKbOrchestratorOptions options,
        ILogger<PublishCoordinator> logger)
        => new(provider, orchestrator, store, options,
            new PublishStateDeriver(),
            new CreatorSuppressionRowFilter(new FakeCreatorSuppressionStore(), new FakeCreatorIdentityResolver()),
            TimeProvider.System, logger);

    private static T Unused<T>() where T : class => DispatchProxy.Create<T, UnusedDependency>();

    public class UnusedDependency : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            => throw new NotSupportedException("Export must not use this dependency.");
    }

    private sealed class RecordingLogger : ILogger<PublishCoordinator>
    {
        public List<(LogLevel Level, Exception? Exception, IReadOnlyList<KeyValuePair<string, object?>> Values)> Entries { get; } = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Entries.Add((logLevel, exception, ((IEnumerable<KeyValuePair<string, object?>>)state!).ToArray()));
    }


}
