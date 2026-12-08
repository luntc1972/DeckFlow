using System.Reflection;
using Microsoft.Extensions.Logging;
using DeckFlow.Core.Content;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Orchestration;
using DeckFlow.Studio.Services;
using DeckFlow.Studio.ViewModels;

namespace DeckFlow.Studio.Tests;

public sealed class PublishExportFailureTests
{
    [Fact]
    public async Task ExportToPrivateRootAsync_MissingApprovedBody_PreservesPreviousSeed()
    {
        var root = Path.Combine(Path.GetTempPath(), "publish-failure-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var provider = new StudioPrivateKbRootProvider(null, root);
            var seed = provider.GetRoot().SeedFile;
            Directory.CreateDirectory(Path.GetDirectoryName(seed)!);
            var previous = System.Text.Encoding.UTF8.GetBytes("previous seed\r\n");
            await File.WriteAllBytesAsync(seed, previous);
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
                Unused<IBlockedVideoStore>(), Unused<IContentHarvestRunStore>(),
                Unused<ILlmSpendLedger>(), Unused<IWhisperSpendLedger>(), Unused<ILlmDistillationService>(),
                Unused<IYouTubeChannelVideoLister>(), Unused<ITranscriptSource>(), Unused<IFfmpegAudioChunker>(),
                () => DateTimeOffset.UtcNow, options);
            var logger = new RecordingLogger();
            var coordinator = new PublishCoordinator(provider, orchestrator, store, options,
                new PublishStateDeriver(),
                new CreatorSuppressionRowFilter(new FakeCreatorSuppressionStore(), new FakeCreatorIdentityResolver()),
                TimeProvider.System, logger);

            var result = await coordinator.ExportToPrivateRootAsync(root, new Progress(), CancellationToken.None);

            Assert.Equal(previous, await File.ReadAllBytesAsync(seed));
            Assert.Equal(PublishExportStatus.ArtifactCopyFailed, result.Status);
            Assert.Empty(store.StampCalls);
            const string artifactPath = "content-kb/test-creator/missing.md";
            Assert.Contains(artifactPath, result.FailedArtifactPath);
            Assert.DoesNotContain(root, result.FailedArtifactPath);
            Assert.Empty(result.SeedExportMessage);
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

    private sealed class Progress : IOrchestratorProgress
    {
        public void Report(string message) { }
    }
}
