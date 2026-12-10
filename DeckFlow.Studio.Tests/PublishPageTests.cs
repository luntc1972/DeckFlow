using Bunit;
using DeckFlow.Core.Content;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Orchestration;
using DeckFlow.Studio.Pages;
using DeckFlow.Studio.Services;
using DeckFlow.Studio.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DeckFlow.Studio.Tests;

/// <summary>bUnit tests for the private-root Publish action.</summary>
public sealed class PublishPageTests : BunitContext
{
    private FakeContentSiteIndexStore _lastStore = default!;

    private IRenderedComponent<Publish> RenderPublish(
        string? root,
        IReadOnlyList<ContentSiteIndexRow>? rows = null,
        FakeContentKbOrchestrator? orchestrator = null,
        CapturingLoggerProvider? loggerProvider = null,
        IReadOnlyList<string>? suppressedCreators = null)
    {
        var store = new FakeContentSiteIndexStore();
        _lastStore = store;
        store.Rows.AddRange(rows ?? Array.Empty<ContentSiteIndexRow>());
        var suppressionStore = new FakeCreatorSuppressionStore();
        foreach (var creator in suppressedCreators ?? Array.Empty<string>())
        {
            suppressionStore.Suppressed.Add(creator);
        }
        Services.AddLogging(logging =>
        {
            if (loggerProvider is not null)
            {
                logging.AddProvider(loggerProvider);
            }
        });
        Services.AddSingleton<IContentKbOrchestrator>(orchestrator ?? new FakeContentKbOrchestrator());
        Services.AddSingleton<IContentSiteIndexStore>(store);
        Services.AddSingleton<ICreatorSuppressionStore>(suppressionStore);
        Services.AddSingleton<ICreatorIdentityResolver>(new FakeCreatorIdentityResolver());
        Services.AddSingleton(new ContentKbOrchestratorOptions { ArtifactRoot = Path.Combine(Path.GetTempPath(), "content-kb") });
        Services.AddSingleton<PublishStateDeriver>();
        Services.AddSingleton<CreatorSuppressionRowFilter>();
        Services.AddSingleton<IPrivateKbRootProvider>(new StudioPrivateKbRootProvider(null, root));
        Services.AddSingleton(TimeProvider.System);
        Services.AddScoped<PublishCoordinator>();
        return Render<Publish>();
    }

    private static ContentSiteIndexRow MakeApprovedRow(long id, string videoId, bool pushed = false, bool visible = false)
        => new()
        {
            Id = id,
            Source = "test-channel",
            Title = $"Video {id}",
            VideoUrl = $"https://youtu.be/{videoId}",
            ArtifactPath = $"content-kb/test-channel/{videoId}.md",
            IndexedUtc = DateTimeOffset.UtcNow,
            ApprovalStatus = "approved",
            ArchetypeTags = Array.Empty<string>(),
            BracketTags = Array.Empty<string>(),
            CardCategoryTags = Array.Empty<string>(),
            YoutubeVideoId = videoId,
            PushedToProdUtc = pushed ? DateTimeOffset.UtcNow : null,
            IsVisible = visible,
        };

    [Fact]
    public async Task ExportToPrivateRoot_UnsetRoot_ShowsNamedOperatorError()
    {
        var cut = RenderPublish(null, new[] { MakeApprovedRow(1, "first") });

        cut.WaitForAssertion(() => Assert.False(cut.Find("button.btn-primary").HasAttribute("disabled")));
        await cut.ClickAsync("button.btn-primary");

        cut.WaitForAssertion(() => Assert.Contains("DECKFLOW_KB_ROOT", cut.Markup));
    }

    [Fact]
    public void PublishPage_RendersOnlyPrivateRootExportAction()
    {
        var cut = RenderPublish(null);

        Assert.Contains("Export to private KB root", cut.Markup);
        Assert.DoesNotContain("Commit", cut.Markup, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("branch", cut.Markup, StringComparison.OrdinalIgnoreCase);
        var publishSource = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../DeckFlow.Studio/Pages/Publish.razor"));
        Assert.DoesNotContain("Commit", File.ReadAllText(publishSource), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void PublishPage_ZeroApprovedRows_DisablesExport()
    {
        var cut = RenderPublish(null);

        cut.WaitForAssertion(() => Assert.True(cut.Find("button.btn-primary").HasAttribute("disabled")));
    }

    [Fact]
    public void PublishPage_ApprovedRows_RendersCountAndPublishStateSummary()
    {
        var rows = new[]
        {
            MakeApprovedRow(1, "first"),
            MakeApprovedRow(2, "second", pushed: true, visible: true),
        };
        var cut = RenderPublish(null, rows);

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("<strong>2</strong>", cut.Markup);
            Assert.Contains("entries", cut.Markup);
            Assert.Contains("approved and ready to export", cut.Markup);
            Assert.Contains("Never published", cut.Markup);
            Assert.Contains("Published", cut.Markup);
        });
    }

    [Fact]
    public async Task ExportToPrivateRoot_ApprovedRows_ExportsAndStampsRows()
    {
        var root = Path.Combine(Path.GetTempPath(), "deckflow-private-root-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var rows = new[] { MakeApprovedRow(1, "first") };
            var orchestrator = new FakeContentKbOrchestrator
            {
                ApprovedRowsOnRead = _ => [ApprovedArtifact.From(rows[0])],
            };
            var cut = RenderPublish(root, rows, orchestrator);

            cut.WaitForAssertion(() => Assert.False(cut.Find("button.btn-primary").HasAttribute("disabled")));
            Assert.Equal("1", cut.Find(".badge.bg-secondary + .text-muted").TextContent);
            await cut.ClickAsync("button.btn-primary");

            cut.WaitForAssertion(() =>
            {
                Assert.Single(orchestrator.CopyArtifactsCalls);
                Assert.Contains("Approved content exported to the private KB root.", cut.Markup);
                Assert.Single(_lastStore.StampCalls);
                Assert.DoesNotContain("unpublished item(s) were skipped", cut.Markup);
                Assert.Empty(cut.FindAll(".badge.bg-secondary"));
                Assert.Equal("1", cut.Find(".badge.bg-success + .text-muted").TextContent);
            });
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExportToPrivateRoot_SkipsUnpublishedRowsOnlyWhenFileExists(bool unpublished)
    {
        var root = Path.Combine(Path.GetTempPath(), "deckflow-private-root-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var rows = new[] { MakeApprovedRow(1, "first"), MakeApprovedRow(2, "second") };
            var approved = rows.Select(ApprovedArtifact.From).ToArray();
            if (unpublished)
            {
                var folder = Path.Combine(root, "unpublished", "test-channel");
                Directory.CreateDirectory(folder);
                File.WriteAllText(Path.Combine(folder, "first.md"), "Unpublished content");
            }

            var orchestrator = new FakeContentKbOrchestrator { ApprovedRowsOnRead = _ => approved };
            var loggerProvider = new CapturingLoggerProvider();
            RenderPublish(root, rows, orchestrator, loggerProvider);
            var coordinator = Services.GetRequiredService<PublishCoordinator>();
            var result = await coordinator.ExportToPrivateRootAsync(Path.GetTempPath(), CancellationToken.None);
            var remaining = unpublished ? approved[1..] : approved;
            var expectedPaths = remaining.Select(row => row.ArtifactPath).ToArray();

            Assert.Equal(PublishExportStatus.Success, result.Status);
            Assert.Equal(expectedPaths, Assert.Single(orchestrator.CopyArtifactsCalls));
            Assert.Equal(expectedPaths, result.WrittenPaths);
            Assert.Equal(remaining.Select(row => (row.NaturalKeyType, row.NaturalKeyValue)), Assert.Single(_lastStore.StampCalls).Keys);
            Assert.Equal(unpublished ? new[] { approved[0].ArtifactPath } : Array.Empty<string>(), result.SkippedUnpublishedPaths);
            var skipLogs = loggerProvider.Logger.Entries.Where(entry => entry.Level == LogLevel.Information &&
                entry.Message.StartsWith("Skipped ") && entry.Message.EndsWith(" unpublished artifacts during export."));
            if (unpublished)
            {
                Assert.Equal("Skipped 1 unpublished artifacts during export.", Assert.Single(skipLogs).Message);
            }
            else
            {
                Assert.Empty(skipLogs);
            }
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData("content-kb/test-channel/../first.md")]
    [InlineData("content-kb/../first.md")]
    [InlineData("content-kb/test-channel/first.txt")]
    [InlineData("unpublished/test-channel/first.md")]
    [InlineData("content-kb/test-channel/first.md/")]
    [InlineData("content-kb\\test-channel\\first.md")]
    public void TryResolveUnpublished_RejectsOddPaths(string artifactPath)
    {
        var root = new PrivateKbRoot(Path.GetTempPath());
        Assert.False(PublishedArtifactPaths.TryResolveUnpublished(root, artifactPath, out _));
    }

    [Fact]
    public async Task ExportToPrivateRoot_UnpublishedRow_ShowsSkippedInfo()
    {
        var root = Path.Combine(Path.GetTempPath(), "deckflow-private-root-" + Guid.NewGuid().ToString("N"));
        var folder = Path.Combine(root, "unpublished", "test-channel");
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllText(Path.Combine(folder, "first.md"), "Unpublished content");
            var rows = new[] { MakeApprovedRow(1, "first"), MakeApprovedRow(2, "second") };
            var orchestrator = new FakeContentKbOrchestrator { ApprovedRowsOnRead = _ => rows.Select(ApprovedArtifact.From).ToArray() };
            var cut = RenderPublish(root, rows, orchestrator);
            cut.WaitForAssertion(() => Assert.False(cut.Find("button.btn-primary").HasAttribute("disabled")));
            await cut.ClickAsync("button.btn-primary");

            cut.WaitForAssertion(() => Assert.Contains(
                "1 unpublished item(s) were skipped. Restore them on the Published page to publish again.", cut.Markup));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ExportToPrivateRoot_StampFailure_ShowsWarningWithSuccess()
    {
        var root = Path.Combine(Path.GetTempPath(), "deckflow-private-root-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var rows = new[] { MakeApprovedRow(1, "first") };
            var orchestrator = new FakeContentKbOrchestrator();
            var cut = RenderPublish(root, rows, orchestrator);

            cut.WaitForAssertion(() => Assert.False(cut.Find("button.btn-primary").HasAttribute("disabled")));
            _lastStore.ThrowOnStamp = new IOException("stamp failed");
            await cut.ClickAsync("button.btn-primary");

            cut.WaitForAssertion(() =>
            {
                Assert.Single(orchestrator.CopyArtifactsCalls);
                Assert.Contains("Approved content exported to the private KB root.", cut.Markup);
                Assert.Equal("Exported, but the publish state could not be recorded.", cut.Find(".alert-warning").TextContent);
                Assert.Empty(cut.FindAll(".alert-danger"));
            });
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExportToPrivateRoot_RefreshFails_PreservesSuccessAndOldSummary(bool cancelled)
    {
        var root = Path.Combine(Path.GetTempPath(), "deckflow-private-root-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var rows = new[] { MakeApprovedRow(1, "first") };
            var cut = RenderPublish(root, rows);
            cut.WaitForAssertion(() => Assert.False(cut.Find("button.btn-primary").HasAttribute("disabled")));
            _lastStore.ThrowOnApprovedReadAfterStamp = cancelled ? new OperationCanceledException() : new IOException("refresh failed");
            await cut.ClickAsync("button.btn-primary");

            cut.WaitForAssertion(() =>
            {
                Assert.Single(_lastStore.StampCalls);
                Assert.Contains("Approved content exported to the private KB root.", cut.Find(".alert-success").TextContent);
                Assert.Empty(cut.FindAll(".alert-danger"));
                Assert.Equal("1", cut.Find(".badge.bg-secondary + .text-muted").TextContent);
                Assert.Equal(cancelled ? 0 : 1, cut.FindAll(".alert-warning").Count);
                if (!cancelled)
                {
                    Assert.Equal("Exported, but the publish state summary could not be refreshed.", cut.Find(".alert-warning").TextContent);
                }
            });
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ExportToPrivateRoot_ReloadFindsNoApprovedRows_ShowsMessageAndDisablesExport()
    {
        var root = Path.Combine(Path.GetTempPath(), "deckflow-private-root-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var orchestrator = new FakeContentKbOrchestrator();
            var cut = RenderPublish(root, new[] { MakeApprovedRow(1, "first") }, orchestrator);

            cut.WaitForAssertion(() => Assert.False(cut.Find("button.btn-primary").HasAttribute("disabled")));
            _lastStore.Rows.Clear();
            await cut.ClickAsync("button.btn-primary");

            cut.WaitForAssertion(() =>
            {
                Assert.Contains("Nothing is approved for export.", cut.Markup);
                Assert.True(cut.Find("button.btn-primary").HasAttribute("disabled"));
                Assert.Empty(orchestrator.CopyArtifactsCalls);
            });
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void PublishPage_SuppressedCreator_ExcludesItFromApprovedCount()
    {
        var rows = new[]
        {
            MakeApprovedRow(1, "blocked") with { Source = "blocked-creator" },
            MakeApprovedRow(2, "control") with { Source = "allowed-creator" },
        };
        var cut = RenderPublish(null, rows, suppressedCreators: new[] { "blocked-creator" });

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("<strong>1</strong>", cut.Markup);
            Assert.Contains("entry", cut.Markup);
            Assert.Contains("approved and ready to export", cut.Markup);
        });
    }

    [Theory]
    [InlineData(true, "Could not copy approved content body 'content-kb/test-creator/missing.md' to the private KB root.")]
    [InlineData(false, "Could not copy approved content bodies to the private KB root.")]
    public async Task ExportToPrivateRoot_MissingBody_ShowsCopyFailureMessage(bool hasArtifactPath, string expectedMessage)
    {
        var root = Path.Combine(Path.GetTempPath(), "publish-page-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            const string artifactPath = "content-kb/test-creator/missing.md";
            var orchestrator = new FakeContentKbOrchestrator
            {
                ThrowOnCopy = hasArtifactPath
                    ? new ContentArtifactCopyException(artifactPath, new FileNotFoundException("Missing approved body"))
                    : new IOException("Missing approved body"),
            };
            var cut = RenderPublish(root, new[] { MakeApprovedRow(1, "test-video") }, orchestrator);
            cut.WaitForAssertion(() => Assert.False(cut.Find("button.btn-primary").HasAttribute("disabled")));
            await cut.ClickAsync("button.btn-primary");
            cut.WaitForAssertion(() =>
            {
                var message = cut.Find(".alert-danger").TextContent;
                Assert.Equal(expectedMessage, message);
                Assert.DoesNotContain(root, message);
            });
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ExportToPrivateRoot_UnexpectedException_ShowsSanitizedErrorAndLogsException()
    {
        var root = Path.Combine(Path.GetTempPath(), "deckflow-private-root-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var loggerProvider = new CapturingLoggerProvider();
            var exception = new InvalidOperationException("connection string password=hunter2");
            var cut = RenderPublish(root, new[] { MakeApprovedRow(1, "first") }, new FakeContentKbOrchestrator(), loggerProvider);

            cut.WaitForAssertion(() => Assert.False(cut.Find("button.btn-primary").HasAttribute("disabled")));
            _lastStore.ThrowOnApprovedRead = exception;
            await cut.ClickAsync("button.btn-primary");

            cut.WaitForAssertion(() =>
            {
                Assert.Contains("Export failed — check the Studio logs and retry.", cut.Markup);
                Assert.DoesNotContain("password=hunter2", cut.Markup);
                Assert.Contains(loggerProvider.Logger.Entries, entry => entry.Level == LogLevel.Error && entry.Exception == exception);
            });
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
