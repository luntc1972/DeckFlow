using Dapper;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Models;
using DeckFlow.Core.Normalization;
using Microsoft.Data.Sqlite;

namespace DeckFlow.Core.Tests;

/// <summary>
/// Integration tests for <see cref="ArchidektDeckCacheSession"/> covering harvest-run pagination,
/// per-deck import, and knowledge-cache persistence against a temporary SQLite database.
/// </summary>
public sealed class ArchidektDeckCacheSessionTests : IDisposable
{
    private readonly string _databasePath;
    private readonly string _tempDirectory;

    public ArchidektDeckCacheSessionTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "DeckFlow.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDirectory);
        _databasePath = Path.Combine(_tempDirectory, "category-knowledge.db");
    }

    [Fact]
    public void ArchidektCacheRunResult_DecksDrained_SumsEveryDisposition()
    {
        var result = new ArchidektCacheRunResult(1, 2, 3, 4, 5, TimeSpan.Zero);

        Assert.Equal(10, result.DecksDrained);
    }

    [Fact]
    public async Task RunAsync_WaitsForFullDurationWhenQueueRunsDry()
    {
        var repository = new CategoryKnowledgeRepository(_databasePath);
        await repository.EnsureSchemaAsync();

        var timeProvider = new AdvancingTimeProvider();
        var session = new ArchidektDeckCacheSession(
            repository,
            new FakeDeckImporter(),
            new FakeRecentDecksImporter(),
            idlePollDelay: TimeSpan.FromMilliseconds(20),
            timeProvider: timeProvider);

        var result = await session.RunAsync(TimeSpan.FromMilliseconds(70), cancellationToken: CancellationToken.None);

        Assert.Equal(TimeSpan.FromMilliseconds(70), result.Duration);
    }

    [Fact]
    public async Task RunAsync_WaitsForFullDurationWhenRecentDeckFetchFails()
    {
        var repository = new CategoryKnowledgeRepository(_databasePath);
        await repository.EnsureSchemaAsync();

        var timeProvider = new AdvancingTimeProvider();
        var session = new ArchidektDeckCacheSession(
            repository,
            new FakeDeckImporter(),
            new ThrowingRecentDecksImporter(),
            idlePollDelay: TimeSpan.FromMilliseconds(20),
            timeProvider: timeProvider);

        var result = await session.RunAsync(TimeSpan.FromMilliseconds(70), cancellationToken: CancellationToken.None);

        Assert.Equal(TimeSpan.FromMilliseconds(70), result.Duration);
    }

    [Fact]
    public async Task RunAsync_RateLimitTripDuringListing_ThrowsAfterOneListingCall()
    {
        var repository = new CategoryKnowledgeRepository(_databasePath);
        await repository.EnsureSchemaAsync();
        var recentImporter = new ThrowingRecentDecksImporter(() => new ArchidektRateLimitedException("Simulated Archidekt rate limit.", TimeSpan.FromSeconds(120)));
        // Why: fake time keeps the duration budget from expiring mid-drain under load.
        var session = new ArchidektDeckCacheSession(repository, new FakeDeckImporter(), recentImporter, idlePollDelay: TimeSpan.FromMilliseconds(100), timeProvider: new AdvancingTimeProvider());

        var result = await session.RunAsync(TimeSpan.FromSeconds(2), fetchBatchSize: 1);

        Assert.Equal(1, recentImporter.Calls);
        Assert.True(result.RateLimited);
        Assert.Equal(TimeSpan.FromSeconds(120), result.RetryAfter);
    }

    [Fact]
    public async Task RunAsync_RateLimitTripDuringDeckImport_ThrowsAndLeavesTrippedDeckPending()
    {
        var repository = new CategoryKnowledgeRepository(_databasePath);
        await repository.EnsureSchemaAsync();
        await repository.AddDeckIdsAsync(new[] { "deck-1-ok", "deck-2-rate-limited", "deck-3-ok" });
        var importer = new ThrowingRateLimitedDeckImporter();
        var session = new ArchidektDeckCacheSession(repository, importer, new FakeRecentDecksImporter(), idlePollDelay: TimeSpan.FromMilliseconds(100), timeProvider: new AdvancingTimeProvider());

        // Why: the exception derives from HttpRequestException, so without a dedicated catch the session's filters swallow it.
        var result = await session.RunAsync(TimeSpan.FromSeconds(5), fetchBatchSize: 3);

        Assert.Equal(new[] { "deck-1-ok", "deck-2-rate-limited" }, importer.AttemptedDeckIds);
        Assert.True(result.RateLimited);
        Assert.Equal(TimeSpan.FromMinutes(2), result.RetryAfter);
        Assert.Equal(1, result.DecksProcessed);
        Assert.True(await IsDeckProcessedAsync("deck-1-ok"));
        Assert.False(await IsDeckProcessedAsync("deck-2-rate-limited"));
        Assert.False(await IsDeckSkippedAsync("deck-2-rate-limited"));
        Assert.False(await IsDeckProcessedAsync("deck-3-ok"));
        Assert.False(await IsDeckSkippedAsync("deck-3-ok"));
    }

    [Fact]
    public async Task RunAsync_TransientDeckFailures_LeavesRowsPendingAndEndsAfterThree()
    {
        var repository = new CategoryKnowledgeRepository(_databasePath);
        await repository.EnsureSchemaAsync();
        await repository.AddDeckIdsAsync(new[] { "transient-1", "transient-2", "transient-3" });
        var importer = new ThrowingTransientDeckImporter();
        var session = new ArchidektDeckCacheSession(repository, importer, new FakeRecentDecksImporter(), idlePollDelay: TimeSpan.FromMilliseconds(100), timeProvider: new AdvancingTimeProvider());

        var result = await session.RunAsync(TimeSpan.FromSeconds(5), fetchBatchSize: 3);

        Assert.Equal(new[] { "transient-1", "transient-2", "transient-3" }, importer.AttemptedDeckIds);
        Assert.Equal(0, result.DecksSkipped);
        Assert.True(result.EndedEarly);
        foreach (var deckId in importer.AttemptedDeckIds)
        {
            Assert.False(await IsDeckProcessedAsync(deckId));
            Assert.False(await IsDeckSkippedAsync(deckId));
        }
    }

    [Fact]
    public async Task RunAsync_OnlyAttemptedTransientDeckRemains_IdlesLikeDryQueueWithoutRefetch()
    {
        var repository = new CategoryKnowledgeRepository(_databasePath);
        await repository.EnsureSchemaAsync();
        await repository.AddDeckIdsAsync(["transient-1"]);
        var importer = new ThrowingTransientDeckImporter();
        var recentImporter = new FakeRecentDecksImporter();
        var timeProvider = new AdvancingTimeProvider();
        var session = new ArchidektDeckCacheSession(
            repository,
            importer,
            recentImporter,
            idlePollDelay: TimeSpan.FromMilliseconds(250),
            timeProvider: timeProvider);

        var result = await session.RunAsync(TimeSpan.FromSeconds(1), fetchBatchSize: 1);

        Assert.Equal(["transient-1"], importer.AttemptedDeckIds);
        Assert.Equal(TimeSpan.FromSeconds(1), result.Duration);
        // Why: five loop passes (one drain attempt, four idle polls) each make two listing calls.
        Assert.Equal(10, recentImporter.Calls);
        Assert.False(result.EndedEarly);
        Assert.False(await IsDeckProcessedAsync("transient-1"));
        Assert.False(await IsDeckSkippedAsync("transient-1"));
    }

    [Fact]
    public async Task RunAsync_TransientDeckAheadOfPendingDeck_DrainsPendingDeckInSameRun()
    {
        var repository = new CategoryKnowledgeRepository(_databasePath);
        await repository.EnsureSchemaAsync();
        await repository.AddDeckIdsAsync(["transient-1", "good-1"]);
        Assert.Equal(["transient-1", "good-1"], await repository.GetNextUnprocessedDeckIdsAsync(2));
        var importer = new ThrowingTransientOnMarkedDeckImporter();
        using var cancellation = new CancellationTokenSource();
        var progress = new SynchronousProgress<int>(processed => { if (processed >= 1) cancellation.Cancel(); });
        var timeProvider = new AdvancingTimeProvider();
        var session = new ArchidektDeckCacheSession(
            repository,
            importer,
            new FakeRecentDecksImporter(),
            idlePollDelay: TimeSpan.FromMilliseconds(100),
            timeProvider: timeProvider);

        var result = await session.RunAsync(TimeSpan.FromSeconds(10), fetchBatchSize: 1, cancellationToken: cancellation.Token, progress: progress);

        Assert.Equal(["transient-1", "good-1"], importer.AttemptedDeckIds);
        Assert.True(await IsDeckProcessedAsync("good-1"));
        Assert.False(await IsDeckProcessedAsync("transient-1"));
        Assert.False(await IsDeckSkippedAsync("transient-1"));
        Assert.Equal(1, result.DecksProcessed);
        Assert.False(result.EndedEarly);
        // Why: cancellation ends the run before any idle delay advances the fake clock.
        Assert.Equal(TimeSpan.Zero, result.Duration);
    }

    [Fact]
    public async Task RunAsync_TwentyInterleavedTransientDecks_DrainsEveryHealthyDeckAtProductionBatchSize()
    {
        var repository = new CategoryKnowledgeRepository(_databasePath);
        await repository.EnsureSchemaAsync();
        var deckIds = Enumerable.Range(1, 20).SelectMany(i => new[] { $"transient-{i:00}", $"good-{i:00}" }).Append("good-tail").ToList();
        await repository.AddDeckIdsAsync(deckIds);
        Assert.Equal(deckIds, await repository.GetNextUnprocessedDeckIdsAsync(41));
        var importer = new ThrowingTransientOnMarkedDeckImporter();
        using var cancellation = new CancellationTokenSource();
        var progress = new SynchronousProgress<int>(processed => { if (processed >= 21) cancellation.Cancel(); });
        var timeProvider = new AdvancingTimeProvider();
        var session = new ArchidektDeckCacheSession(
            repository,
            importer,
            new FakeRecentDecksImporter(),
            idlePollDelay: TimeSpan.FromMilliseconds(100),
            timeProvider: timeProvider);

        // Why: 20 is CategoryKnowledgeStore.HarvestDeckCount, the production batch for both run kinds.
        var result = await session.RunAsync(TimeSpan.FromSeconds(10), fetchBatchSize: 20, cancellationToken: cancellation.Token, progress: progress);

        var goodIds = deckIds.Where(id => id.StartsWith("good", StringComparison.Ordinal)).ToList();
        var processedGoodIds = new List<string>();
        foreach (var goodId in goodIds)
        {
            if (await IsDeckProcessedAsync(goodId))
            {
                processedGoodIds.Add(goodId);
            }
        }

        Assert.Equal(goodIds, processedGoodIds);
        foreach (var transientId in deckIds.Where(id => id.Contains("transient", StringComparison.Ordinal)))
        {
            Assert.Equal(1, importer.AttemptedDeckIds.Count(attempt => attempt == transientId));
            Assert.False(await IsDeckProcessedAsync(transientId));
            Assert.False(await IsDeckSkippedAsync(transientId));
        }
        Assert.Equal(41, importer.AttemptedDeckIds.Count);
        Assert.Equal(21, result.DecksProcessed);
        Assert.False(result.EndedEarly);
        // Why: cancellation ends the run before any idle delay advances the fake clock.
        Assert.Equal(TimeSpan.Zero, result.Duration);
    }

    [Fact]
    public async Task RunAsync_UsesFetchBatchSizeForDeckProcessing()
    {
        var repository = new CategoryKnowledgeRepository(_databasePath);
        await repository.EnsureSchemaAsync();
        await repository.AddDeckIdsAsync(new[] { "100", "101", "102" });

        var importer = new FakeDeckImporter();
        var session = new ArchidektDeckCacheSession(
            repository,
            importer,
            new FakeRecentDecksImporter(),
            idlePollDelay: TimeSpan.FromMilliseconds(5),
            timeProvider: new AdvancingTimeProvider());

        // Deterministic stop instead of racing a fixed wall-clock window: the old 300 ms budget made
        // this flaky under CI load (the per-deck duration check broke the loop after only 2 of 3
        // decks). RunAsync reports progress synchronously AFTER each deck is fully persisted, so
        // cancelling when the count reaches 3 means all three are done and the run breaks cleanly out
        // of the same per-deck check with the complete result (no idle Task.Delay is hit, so no throw).
        using var cancellation = new CancellationTokenSource();
        var stopWhenAllProcessed = new SynchronousProgress<int>(processed =>
        {
            if (processed >= 3)
            {
                cancellation.Cancel();
            }
        });

        // The duration is only a safety cap; the progress-driven cancel ends the run as soon as the
        // three queued decks are processed, regardless of how slow the runner is.
        var result = await session.RunAsync(
            TimeSpan.FromSeconds(5),
            queueBatchSize: 1,
            fetchBatchSize: 3,
            cancellationToken: cancellation.Token,
            progress: stopWhenAllProcessed);

        Assert.Equal(3, result.DecksProcessed);
        Assert.Equal(3, importer.ImportCalls);
    }

    [Fact]
    public async Task RunAsync_BacklogAtThreshold_CrawlsDeepPageAndAdvancesCursor()
    {
        var repository = new CategoryKnowledgeRepository(_databasePath);
        await repository.EnsureSchemaAsync();
        await repository.SetRecentDeckCrawlPageAsync(7);
        var recentImporter = new RecordingRecentDecksImporter();
        using var cancellation = new CancellationTokenSource();

        await new ArchidektDeckCacheSession(repository, new FakeDeckImporter(), recentImporter, idlePollDelay: TimeSpan.FromMilliseconds(100), timeProvider: new AdvancingTimeProvider())
            .RunAsync(TimeSpan.FromSeconds(1), discoveryBacklogThreshold: 1, cancellationToken: cancellation.Token);

        Assert.Contains(recentImporter.RequestedPages, page => page > 1);
        Assert.True(await repository.GetRecentDeckCrawlPageAsync() > 7);
    }

    [Fact]
    public async Task RunAsync_BacklogAboveThreshold_SkipsDeepCrawlAndPreservesCursor()
    {
        var repository = new CategoryKnowledgeRepository(_databasePath);
        await repository.EnsureSchemaAsync();
        await repository.AddDeckIdsAsync(new[] { "queued" });
        await repository.SetRecentDeckCrawlPageAsync(7);
        var recentImporter = new RecordingRecentDecksImporter();
        var session = new ArchidektDeckCacheSession(
            repository,
            new FakeDeckImporter(),
            recentImporter,
            idlePollDelay: TimeSpan.FromMilliseconds(1),
            timeProvider: new AdvancingTimeProvider());
        using var cancellation = new CancellationTokenSource();
        var stopAfterDeck = new SynchronousProgress<int>(_ => cancellation.Cancel());

        await session.RunAsync(
            TimeSpan.FromSeconds(1),
            discoveryBacklogThreshold: 0,
            cancellationToken: cancellation.Token,
            progress: stopAfterDeck);

        Assert.NotEmpty(recentImporter.RequestedPages);
        Assert.Contains(1, recentImporter.RequestedPages);
        Assert.Equal(7, await repository.GetRecentDeckCrawlPageAsync());
    }

    [Fact]
    public async Task RunAsync_RefreshOnlyListingPage_DrainsRefreshesWithoutCountingThemAsEnqueued()
    {
        var t0 = new DateTimeOffset(2026, 1, 3, 0, 0, 0, TimeSpan.Zero);
        var repository = new CategoryKnowledgeRepository(_databasePath);
        var importer = new FakeDeckImporter { Metadata = CreateMetadata(t0) };
        var recentImporter = new FakeListingRecentDecksImporter
        {
            PageOneRows = new[] { new ArchidektListingDeck("K1", t0), new ArchidektListingDeck("K2", t0) }
        };
        var session = new ArchidektDeckCacheSession(repository, importer, recentImporter, idlePollDelay: TimeSpan.FromMilliseconds(100), timeProvider: new AdvancingTimeProvider());

        await session.RunAsync(TimeSpan.FromSeconds(1));
        recentImporter.RequestedPages.Clear();
        recentImporter.PageOneRows = new[] { new ArchidektListingDeck("K1", t0.AddHours(1)), new ArchidektListingDeck("K2", t0.AddHours(1)) };

        // Why: D-05 and A7 require refreshes to drain without inflating the new-id counter.
        var result = await session.RunAsync(TimeSpan.FromSeconds(1));

        Assert.Equal(0, result.DecksEnqueued);
        Assert.Equal(2, result.DecksDrained);
        Assert.Equal(2, result.DecksUnchanged);
        Assert.Equal(new[] { "K1", "K2", "K1", "K2" }, importer.ImportedDeckIds);
    }

    [Fact]
    public async Task RunAsync_NewIdWithNullUpdatedAt_IsInsertedAndCounted()
    {
        var repository = new CategoryKnowledgeRepository(_databasePath);
        var importer = new FakeDeckImporter { Metadata = CreateMetadata(new DateTimeOffset(2026, 1, 3, 0, 0, 0, TimeSpan.Zero)) };
        var recentImporter = new FakeListingRecentDecksImporter { PageOneRows = new[] { new ArchidektListingDeck("N", null) } };

        // Why: HARV-10's empty timestamp edge still discovers and counts novel deck IDs.
        var result = await new ArchidektDeckCacheSession(repository, importer, recentImporter, idlePollDelay: TimeSpan.FromMilliseconds(100), timeProvider: new AdvancingTimeProvider()).RunAsync(TimeSpan.FromSeconds(1));

        Assert.Equal(1, result.DecksEnqueued);
        Assert.Equal(1, result.DecksAdded);
        Assert.Equal(new[] { "N" }, importer.ImportedDeckIds);
    }

    [Fact]
    public async Task RunAsync_KnownDeckWithNullListingUpdatedAt_IsNotRefetched()
    {
        var t0 = new DateTimeOffset(2026, 1, 3, 0, 0, 0, TimeSpan.Zero);
        var repository = new CategoryKnowledgeRepository(_databasePath);
        var importer = new FakeDeckImporter { Metadata = CreateMetadata(t0) };
        var recentImporter = new FakeListingRecentDecksImporter { PageOneRows = new[] { new ArchidektListingDeck("K", t0) } };
        var session = new ArchidektDeckCacheSession(repository, importer, recentImporter, idlePollDelay: TimeSpan.FromMilliseconds(100), timeProvider: new AdvancingTimeProvider());

        await session.RunAsync(TimeSpan.FromSeconds(1));
        recentImporter.RequestedPages.Clear();
        recentImporter.PageOneRows = new[] { new ArchidektListingDeck("K", null) };

        // Why: a null HARV-10 listing timestamp cannot prove modification and must not requeue K.
        var result = await session.RunAsync(TimeSpan.FromSeconds(1));

        Assert.Equal(new[] { "K" }, importer.ImportedDeckIds);
        Assert.Equal(0, result.DecksEnqueued);
        Assert.Equal(0, result.DecksDrained);
        Assert.True(recentImporter.RequestedPages.Count(page => page == 1) >= 2);
    }

    [Fact]
    public async Task RunAsync_LegacyRowWithNullStoredUpdatedAt_IsRefetchedExactlyOnce()
    {
        var t0 = new DateTimeOffset(2026, 1, 3, 0, 0, 0, TimeSpan.Zero);
        var repository = new CategoryKnowledgeRepository(_databasePath);
        await repository.AddDeckIdsAsync(new[] { "L" });
        await repository.MarkDeckProcessedAsync("L", commanderName: null);
        var importer = new FakeDeckImporter { Metadata = null };
        var recentImporter = new FakeListingRecentDecksImporter { PageOneRows = new[] { new ArchidektListingDeck("L", t0.AddHours(1)) } };

        // Why: D-03's seen baseline stops a legacy NULL/NULL row from requeueing forever.
        var result = await new ArchidektDeckCacheSession(repository, importer, recentImporter, idlePollDelay: TimeSpan.FromMilliseconds(100), timeProvider: new AdvancingTimeProvider()).RunAsync(TimeSpan.FromSeconds(1));

        Assert.Equal(new[] { "L" }, importer.ImportedDeckIds);
        Assert.Equal(0, result.DecksEnqueued);
        Assert.True(recentImporter.RequestedPages.Count(page => page == 1) >= 2);
        Assert.Null((await ReadDeckQueueRowAsync("L")).UpdatedUtc);
    }

    [Fact]
    public async Task RunAsync_ModifiedKnownDeckOnDeepPage_IsRefetchedAndCursorAdvances()
    {
        var t0 = new DateTimeOffset(2026, 1, 3, 0, 0, 0, TimeSpan.Zero);
        var repository = new CategoryKnowledgeRepository(_databasePath);
        var importer = new FakeDeckImporter { Metadata = CreateMetadata(t0) };
        var recentImporter = new FakeListingRecentDecksImporter { PageOneRows = new[] { new ArchidektListingDeck("K", t0) } };
        var session = new ArchidektDeckCacheSession(repository, importer, recentImporter, idlePollDelay: TimeSpan.FromMilliseconds(100), timeProvider: new AdvancingTimeProvider());

        await session.RunAsync(TimeSpan.FromSeconds(1));
        await repository.SetRecentDeckCrawlPageAsync(7);
        recentImporter.RequestedPages.Clear();
        recentImporter.PageOneRows = Array.Empty<ArchidektListingDeck>();
        recentImporter.DeepPageRows = new[] { new ArchidektListingDeck("K", t0.AddHours(1)) };

        // Why: A7 requires deep-page refreshes to drain, while rows advance the deep cursor.
        var result = await session.RunAsync(TimeSpan.FromSeconds(1));

        Assert.Equal(new[] { "K", "K" }, importer.ImportedDeckIds);
        Assert.Equal(0, result.DecksEnqueued);
        Assert.Contains(7, recentImporter.RequestedPages);
        Assert.True(await repository.GetRecentDeckCrawlPageAsync() > 7);
    }

    [Fact]
    public async Task RunAsync_MetadataBearingImport_PersistsMetadata()
    {
        var repository = new CategoryKnowledgeRepository(_databasePath);
        var metadata = new ArchidektDeckMetadata(3, 1, true, DateTimeOffset.Parse("2026-01-01T00:00:00Z"), DateTimeOffset.Parse("2026-01-02T00:00:00Z"), DateTimeOffset.Parse("2026-01-03T00:00:00Z"));
        var importer = new FakeDeckImporter { Metadata = metadata };
        await repository.AddDeckIdsAsync(new[] { "metadata-deck" });

        await new ArchidektDeckCacheSession(repository, importer, new FakeRecentDecksImporter(), idlePollDelay: TimeSpan.FromMilliseconds(10), timeProvider: new AdvancingTimeProvider()).RunAsync(TimeSpan.FromMilliseconds(30));

        var row = await ReadDeckQueueRowAsync("metadata-deck");
        Assert.Equal(1, importer.ImportCalls);
        Assert.Equal(metadata.EdhBracket, row.EdhBracket);
        Assert.Equal(DeckLegality.CommanderDeckFormat, row.DeckFormat);
        Assert.Equal(metadata.Theorycrafted, row.Theorycrafted);
        Assert.Equal(metadata.CapturedUtc, row.CapturedUtc);
    }

    [Fact]
    public async Task RunAsync_UnexpectedDeckException_SkipsDeckAndContinues()
    {
        var repository = new CategoryKnowledgeRepository(_databasePath);
        await repository.AddDeckIdsAsync(new[] { "unexpected" });

        var result = await new ArchidektDeckCacheSession(
            repository,
            new UnexpectedFailureDeckImporter(),
            new FakeRecentDecksImporter(),
            idlePollDelay: TimeSpan.FromMilliseconds(100),
            timeProvider: new AdvancingTimeProvider()).RunAsync(TimeSpan.FromSeconds(5), fetchBatchSize: 5);

        Assert.True(result.DecksSkipped >= 1);
    }

    [Fact]
    public async Task RunAsync_ThreeConsecutiveUnexpectedExceptions_ThrowsAndLeavesThirdDeckPending()
    {
        var repository = new CategoryKnowledgeRepository(_databasePath);
        await repository.AddDeckIdsAsync(new[] { "unexpected-1", "unexpected-2", "unexpected-3" });
        var session = new ArchidektDeckCacheSession(
            repository,
            new UnexpectedFailureDeckImporter(),
            new FakeRecentDecksImporter(),
            idlePollDelay: TimeSpan.FromMilliseconds(100),
            timeProvider: new AdvancingTimeProvider());

        await Assert.ThrowsAsync<Exception>(() => session.RunAsync(TimeSpan.FromSeconds(1), fetchBatchSize: 3));

        Assert.True(await IsDeckSkippedAsync("unexpected-1"));
        Assert.True(await IsDeckSkippedAsync("unexpected-2"));
        Assert.False(await IsDeckSkippedAsync("unexpected-3"));
    }

    [Fact]
    public async Task RunAsync_NonConsecutiveUnexpectedExceptions_SkipsAllUnexpectedDecks()
    {
        var repository = new CategoryKnowledgeRepository(_databasePath);
        await repository.AddDeckIdsAsync(new[] { "unexpected-1", "success-1", "unexpected-2", "success-2", "unexpected-3" });

        var result = await new ArchidektDeckCacheSession(
            repository,
            new SelectiveFailureDeckImporter(),
            new FakeRecentDecksImporter(),
            idlePollDelay: TimeSpan.FromMilliseconds(100),
            timeProvider: new AdvancingTimeProvider()).RunAsync(TimeSpan.FromSeconds(5), fetchBatchSize: 5);

        Assert.Equal(3, result.DecksSkipped);
        Assert.True(await IsDeckSkippedAsync("unexpected-1"));
        Assert.True(await IsDeckSkippedAsync("unexpected-2"));
        Assert.True(await IsDeckSkippedAsync("unexpected-3"));
        Assert.Equal(2, result.DecksProcessed);
    }

    [Fact]
    public async Task RunAsync_ExpectedSkipsDoNotResetUnexpectedFailureBreaker()
    {
        var repository = new CategoryKnowledgeRepository(_databasePath);
        await repository.AddDeckIdsAsync(new[] { "unexpected-1", "expected-skip-1", "unexpected-2", "expected-skip-2", "unexpected-3" });

        await Assert.ThrowsAsync<Exception>(() => new ArchidektDeckCacheSession(
            repository,
            new SelectiveFailureDeckImporter(),
            new FakeRecentDecksImporter(),
            idlePollDelay: TimeSpan.FromMilliseconds(100),
            timeProvider: new AdvancingTimeProvider()).RunAsync(TimeSpan.FromSeconds(5), fetchBatchSize: 5));
    }

    [Fact]
    public async Task RunAsync_ImporterWithoutMetadataSupport_SkipsDeck()
    {
        var repository = new CategoryKnowledgeRepository(_databasePath);
        await repository.AddDeckIdsAsync(new[] { "metadata-unsupported-deck" });

        var result = await new ArchidektDeckCacheSession(
            repository,
            new ImportOnlyDeckImporter(),
            new FakeRecentDecksImporter(),
            idlePollDelay: TimeSpan.FromMilliseconds(10),
            timeProvider: new AdvancingTimeProvider()).RunAsync(TimeSpan.FromMilliseconds(30));

        Assert.True(result.DecksSkipped >= 1);
    }

    [Fact]
    public async Task RunAsync_UnchangedCardList_RefreshesMetadataWithoutRewritingFacts()
    {
        var repository = new CategoryKnowledgeRepository(_databasePath);
        var first = new ArchidektDeckMetadata(3, 1, true, DateTimeOffset.Parse("2026-01-01T00:00:00Z"), null, DateTimeOffset.Parse("2026-01-01T00:00:00Z"));
        var second = new ArchidektDeckMetadata(4, 1, false, DateTimeOffset.Parse("2026-01-01T00:00:00Z"), DateTimeOffset.Parse("2026-01-02T00:00:00Z"), DateTimeOffset.Parse("2026-01-02T00:00:00Z"));
        var importer = new FakeDeckImporter { Metadata = first };
        await repository.AddDeckIdsAsync(new[] { "unchanged-deck" });
        var session = new ArchidektDeckCacheSession(repository, importer, new FakeRecentDecksImporter(), idlePollDelay: TimeSpan.FromMilliseconds(10), timeProvider: new AdvancingTimeProvider());
        await session.RunAsync(TimeSpan.FromMilliseconds(30));
        var before = await ReadDeckQueueRowAsync("unchanged-deck");
        await repository.AddListingRowsAsync(new[] { new ArchidektListingDeck("unchanged-deck", DateTimeOffset.Parse("2026-01-02T00:00:00Z")) });
        importer.Metadata = second;
        await session.RunAsync(TimeSpan.FromMilliseconds(30));
        var after = await ReadDeckQueueRowAsync("unchanged-deck");

        Assert.Equal(2, importer.ImportCalls);
        Assert.Equal(before.ContentHash, after.ContentHash);
        Assert.Equal(second.EdhBracket, after.EdhBracket);
        Assert.Equal(second.CapturedUtc, after.CapturedUtc);
    }

    [Fact]
    public async Task FakeDeckImporter_SuccessPaths_ReturnLegalCommanderDecks()
    {
        var importer = new FakeDeckImporter();
        var entries = await importer.ImportAsync("legal-fake");
        var result = await importer.ImportWithMetadataAsync("legal-fake-metadata");

        Assert.True(DeckLegality.Evaluate(entries, LegalCommanderDeck.ForceCommanderFormat(importer.Metadata)).IsLegal);
        Assert.True(DeckLegality.Evaluate(result.Entries, result.Metadata).IsLegal);
    }

    [Fact]
    public async Task SelectiveFailureDeckImporter_SuccessBranch_ReturnsLegalCommanderDeck()
    {
        var importer = new SelectiveFailureDeckImporter();
        var entries = await importer.ImportAsync("success-fake");
        var result = await importer.ImportWithMetadataAsync("success-fake-metadata");

        Assert.True(DeckLegality.Evaluate(entries, LegalCommanderDeck.Metadata()).IsLegal);
        Assert.True(DeckLegality.Evaluate(result.Entries, result.Metadata).IsLegal);
    }

    [Fact]
    public async Task RunAsync_StoredDeckBecameIllegal_RemovesRowsAndRecordsReason()
    {
        var repository = new CategoryKnowledgeRepository(_databasePath);
        var importer = new FakeDeckImporter();
        var updatedUtc = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var metadata = LegalCommanderDeck.ForceCommanderFormat(CreateMetadata(updatedUtc));
        importer.Results.Enqueue(new(LegalCommanderDeck.Complete([]), metadata));
        var session = new ArchidektDeckCacheSession(repository, importer, new FakeRecentDecksImporter(), idlePollDelay: TimeSpan.FromMilliseconds(100), timeProvider: new AdvancingTimeProvider());

        await repository.AddListingRowsAsync([new ArchidektListingDeck("301", updatedUtc)]);
        await session.RunAsync(TimeSpan.FromSeconds(1));
        var illegalEntries = LegalCommanderDeck.Complete([]);
        illegalEntries[^1] = illegalEntries[^1] with { Quantity = illegalEntries[^1].Quantity - 1 };
        importer.Results.Enqueue(new(illegalEntries, metadata));
        await repository.AddListingRowsAsync([new ArchidektListingDeck("301", updatedUtc.AddHours(1))]);

        var result = await session.RunAsync(TimeSpan.FromSeconds(1));

        Assert.Equal(DeckSkipReasons.WrongSize, await ReadSkipReasonAsync("301"));
        Assert.True(await IsDeckSkippedAsync("301"));
        Assert.True(await IsDeckProcessedAsync("301"));
        Assert.Equal(0, await ReadScalarAsync("SELECT COUNT(1) FROM card_category_observations WHERE source_id = (SELECT id FROM sources WHERE source = 'archidekt_live:301');"));
        Assert.Equal(0, await ReadScalarAsync("SELECT COUNT(1) FROM card_deck_totals WHERE source_id = (SELECT id FROM sources WHERE source = 'archidekt_live:301');"));
        Assert.Equal(await ReadScalarAsync("SELECT COUNT(1) FROM card_category_observations;"), await ReadScalarAsync("SELECT COALESCE(SUM(observation_rows), 0) FROM card_category_summary;"));
        Assert.Equal(await ReadScalarAsync("SELECT COUNT(1) FROM card_category_summary WHERE observation_rows >= 5;"), await ReadScalarAsync("SELECT COUNT(1) FROM card_category_qualified;"));
        Assert.Null(await repository.GetContentHashAsync("301"));
        Assert.Equal(1, result.DecksSkipped);
    }

    [Fact]
    public Task RunAsync_FreshDeckWrongFormat_IsSkippedWithNotCommanderFormat()
        => AssertFreshDeckRejectedAsync("wrong-format", LegalCommanderDeck.Complete([]), LegalCommanderDeck.Metadata() with { DeckFormat = 1 }, DeckSkipReasons.NotCommanderFormat);

    [Fact]
    public Task RunAsync_FreshDeckNullMetadata_IsSkippedWithNotCommanderFormat()
        => AssertFreshDeckRejectedAsync("null-metadata", LegalCommanderDeck.Complete([]), null, DeckSkipReasons.NotCommanderFormat);

    [Fact]
    public Task RunAsync_FreshDeckNoCommander_IsSkippedWithNoCommander()
        => AssertFreshDeckRejectedAsync("no-commander", LegalCommanderDeck.Complete([]).Where(entry => entry.Board != "commander").ToList(), LegalCommanderDeck.Metadata(), DeckSkipReasons.NoCommander);

    [Fact]
    public async Task RunAsync_FreshDeckNinetyNineCards_IsSkippedWithWrongSize()
    {
        var entries = LegalCommanderDeck.Complete([]);
        entries[^1] = entries[^1] with { Quantity = entries[^1].Quantity - 1 };
        await AssertFreshDeckRejectedAsync("ninety-nine", entries, LegalCommanderDeck.Metadata(), DeckSkipReasons.WrongSize);
    }

    [Fact]
    public async Task RunAsync_FreshDeckOneHundredOneCards_IsSkippedWithWrongSize()
    {
        var entries = LegalCommanderDeck.Complete([]);
        entries[^1] = entries[^1] with { Quantity = entries[^1].Quantity + 1 };
        await AssertFreshDeckRejectedAsync("one-hundred-one", entries, LegalCommanderDeck.Metadata(), DeckSkipReasons.WrongSize);
    }

    [Fact]
    public async Task RunAsync_FreshDeckWithSideboardAndMaybeboard_IsStored()
    {
        var entries = LegalCommanderDeck.Complete([]);
        entries.Add(new DeckEntry { Name = "Sideboard", NormalizedName = "sideboard", Quantity = 1, Board = "sideboard", Category = "Ramp" });
        entries.Add(new DeckEntry { Name = "Maybeboard", NormalizedName = "maybeboard", Quantity = 1, Board = "maybeboard", Category = "Ramp" });

        var result = await RunFreshDeckAsync("extra-boards", entries, LegalCommanderDeck.Metadata());

        Assert.Equal(1, result.DecksAdded);
        Assert.Equal(0, result.DecksSkipped);
    }

    [Fact]
    public async Task RunAsync_PartnerPairDeck_IsStored()
    {
        var entries = LegalCommanderDeck.Complete([]);
        entries[^1] = entries[^1] with { Quantity = entries[^1].Quantity - 1 };
        entries.Add(new DeckEntry { Name = "Partner Commander", NormalizedName = "partner commander", Quantity = 1, Board = "commander" });

        var result = await RunFreshDeckAsync("partner-pair", entries, LegalCommanderDeck.Metadata());

        Assert.Equal(1, result.DecksAdded);
        Assert.Equal(0, result.DecksSkipped);
    }

    [Fact]
    public async Task RunAsync_UnchangedEntriesButFormatChanged_RejectedBeforeHashShortCircuit()
    {
        var repository = new CategoryKnowledgeRepository(_databasePath);
        var importer = new FakeDeckImporter();
        var updatedUtc = DateTimeOffset.Parse("2026-01-01T00:00:00Z");
        importer.Results.Enqueue(new(LegalCommanderDeck.Complete([]), LegalCommanderDeck.Metadata(updatedUtc)));
        var session = new ArchidektDeckCacheSession(repository, importer, new FakeRecentDecksImporter(), idlePollDelay: TimeSpan.FromMilliseconds(100), timeProvider: new AdvancingTimeProvider());
        await repository.AddListingRowsAsync([new ArchidektListingDeck("format-changed", updatedUtc)]);
        await session.RunAsync(TimeSpan.FromSeconds(1));
        importer.Results.Enqueue(new(LegalCommanderDeck.Complete([]), LegalCommanderDeck.Metadata(updatedUtc.AddHours(1)) with { DeckFormat = 1 }));
        await repository.AddListingRowsAsync([new ArchidektListingDeck("format-changed", updatedUtc.AddHours(1))]);

        var result = await session.RunAsync(TimeSpan.FromSeconds(1));

        Assert.Equal(DeckSkipReasons.NotCommanderFormat, await ReadSkipReasonAsync("format-changed"));
        Assert.Null((await ReadDeckQueueRowAsync("format-changed")).ContentHash);
        Assert.Equal(0, await ReadScalarAsync("SELECT COUNT(1) FROM card_category_observations WHERE source_id = (SELECT id FROM sources WHERE source = 'archidekt_live:format-changed');"));
        Assert.Equal(0, await ReadScalarAsync("SELECT COUNT(1) FROM card_deck_totals WHERE source_id = (SELECT id FROM sources WHERE source = 'archidekt_live:format-changed');"));
        Assert.Equal(1, result.DecksSkipped);
    }

    [Fact]
    public async Task RunAsync_ImportFails_RecordsFetchFailure()
    {
        var importer = new FakeDeckImporter { Exception = new HttpRequestException("fixture failure") };
        var repository = new CategoryKnowledgeRepository(_databasePath);
        await repository.AddDeckIdsAsync(["fetch-failure"]);

        var result = await new ArchidektDeckCacheSession(repository, importer, new FakeRecentDecksImporter(), idlePollDelay: TimeSpan.FromMilliseconds(100), timeProvider: new AdvancingTimeProvider()).RunAsync(TimeSpan.FromSeconds(1));

        Assert.Equal(DeckSkipReasons.FetchFailure, await ReadSkipReasonAsync("fetch-failure"));
        Assert.Equal(1, result.DecksSkipped);
    }

    [Fact]
    public async Task RunAsync_CorrectedCommaLabelReplacesLegacyFactsOnce()
    {
        const string deckId = "comma-refresh";
        var repository = new CategoryKnowledgeRepository(_databasePath);
        var importer = new FakeDeckImporter();
        var session = CreateCategoryRefreshSession(repository, importer);
        var start = DateTimeOffset.Parse("2026-01-01T00:00:00Z");
        var legacy = LegalCommanderDeck.Complete([CategoryEntry("Tokens, Copy")]);
        var corrected = LegalCommanderDeck.Complete([CategoryEntry("Tokens, Copy", ["Tokens, Copy"])]);
        await SeedLegacyCategoryDeckAsync(repository, deckId, legacy, start);
        const string observationsSql = """
            SELECT category, count, deck_count
            FROM card_category_observations
            WHERE card_name = 'Sol Ring'
            ORDER BY category;
            """;
        await using var connection = new SqliteConnection($"Data Source={_databasePath}");
        Assert.Equal(new[] { ("Copy", 1, 1), ("Tokens", 1, 1) },
            await connection.QueryAsync<(string Category, int Quantity, int DeckCount)>(observationsSql));

        var refresh = await RefreshCategoryDeckAsync(repository, importer, session, deckId, corrected, start.AddHours(1));

        Assert.Equal(1, refresh.DecksUpdated);
        Assert.Equal(DeckCategoryCacheWriter.ComputeCanonicalHash(corrected), await repository.GetContentHashAsync(deckId));
        Assert.Equal(1, (await RefreshCategoryDeckAsync(repository, importer, session, deckId, corrected, start.AddHours(2))).DecksUnchanged);
        Assert.Equal(("Tokens, Copy", 1, 1),
            await connection.QuerySingleAsync<(string Category, int Quantity, int DeckCount)>(observationsSql));
        Assert.Equal(1, (await repository.GetCardDeckTotalsAsync("Sol Ring")).TotalDeckCount);
    }

    [Theory]
    [InlineData("legacy-comma", true, true)]
    [InlineData("legacy-cross-entry", true, true)]
    [InlineData("new-writer-cross-entry", false, true)]
    [InlineData("tokens-copy-count", false, false)]
    [InlineData("duplicate-quantity-collision", false, true)]
    [InlineData("added-card", false, false)]
    public async Task RunAsync_PruneRefreshUsesSingleLegacyFingerprint(string scenario, bool seedLegacy, bool stillPruned)
    {
        var repository = new CategoryKnowledgeRepository(_databasePath);
        var importer = new FakeDeckImporter();
        var session = CreateCategoryRefreshSession(repository, importer);
        var start = DateTimeOffset.Parse("2026-01-01T00:00:00Z");
        var (before, after) = scenario switch
        {
            "legacy-comma" => (
                new[] { CategoryEntry("Tokens, Copy") },
                new[] { CategoryEntry("Tokens, Copy", ["Tokens, Copy"]) }),
            "legacy-cross-entry" or "new-writer-cross-entry" => (
                new[]
                {
                    CategoryEntry("Tokens", seedLegacy ? null : ["Tokens"]),
                    CategoryEntry("Tokens, Copy", seedLegacy ? null : ["Tokens, Copy"], quantity: 2)
                },
                new[] { CategoryEntry("Tokens", ["Tokens"]), CategoryEntry("Tokens, Copy", ["Tokens, Copy"], quantity: 2) }),
            "tokens-copy-count" => (
                new[] { CategoryEntry("Tokens", ["Tokens"]) },
                new[] { CategoryEntry("Tokens", ["Tokens"]), CategoryEntry("Tokens, Copy", ["Tokens, Copy"]) }),
            "duplicate-quantity-collision" => (
                new[] { CategoryEntry("Ramp", ["Ramp"], quantity: 2) },
                new[] { CategoryEntry("Ramp,Ramp", ["Ramp", "Ramp"]) }),
            "added-card" => (
                new[] { CategoryEntry("Ramp", ["Ramp"]) },
                new[] { CategoryEntry("Ramp", ["Ramp"]), CategoryEntry("Ramp", ["Ramp"]) with
                    { Name = "Arcane Signet", NormalizedName = "arcane signet" } }),
            _ => throw new ArgumentOutOfRangeException(nameof(scenario))
        };
        var baseline = LegalCommanderDeck.Complete(before);
        var fetched = LegalCommanderDeck.Complete(after);
        if (seedLegacy)
        {
            await SeedLegacyCategoryDeckAsync(repository, scenario, baseline, start);
        }
        else
        {
            Assert.Equal(1, (await RefreshCategoryDeckAsync(repository, importer, session, scenario, baseline, start)).DecksAdded);
        }

        var legacyFingerprint = DeckCategoryCacheWriter.ComputeCoreFingerprint(baseline);
        await using var connection = new SqliteConnection($"Data Source={_databasePath}");
        Assert.Equal(seedLegacy ? null : legacyFingerprint, await connection.QuerySingleAsync<string?>(
            "SELECT retention_core_fingerprint FROM deck_queue WHERE deck_id = @scenario;", new { scenario }));
        await PruneCategoryDeckAsync(repository, connection, scenario);
        Assert.Equal(legacyFingerprint, await repository.GetRetentionCoreHashAsync(scenario));

        var result = await RefreshCategoryDeckAsync(repository, importer, session, scenario, fetched, start.AddHours(1));

        Assert.Equal(stillPruned ? 1 : 0, result.DecksSkipped);
        Assert.Equal(stillPruned ? 0 : 1, result.DecksProcessed);
        Assert.Equal(stillPruned ? DeckSkipReasons.Retention : null, await ReadSkipReasonAsync(scenario));
        Assert.Equal(stillPruned ? legacyFingerprint : null, await repository.GetRetentionCoreHashAsync(scenario));
        Assert.Equal(!stillPruned, await repository.HasSourceDataAsync($"archidekt_live:{scenario}"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RunAsync_UnchangedHashRefreshesRetentionFingerprintBeforePrune(bool clearStoredFingerprint)
    {
        const string deckId = "case-only-refresh";
        var repository = new CategoryKnowledgeRepository(_databasePath);
        var importer = new FakeDeckImporter();
        var session = CreateCategoryRefreshSession(repository, importer);
        var start = DateTimeOffset.Parse("2026-01-01T00:00:00Z");
        var baseline = LegalCommanderDeck.Complete([CategoryEntry("Ramp", ["Ramp"])]);
        var fetched = LegalCommanderDeck.Complete([CategoryEntry("Ramp, ramp", ["Ramp", "ramp"])]);
        Assert.Equal(1, (await RefreshCategoryDeckAsync(repository, importer, session, deckId, baseline, start)).DecksAdded);
        await using var connection = new SqliteConnection($"Data Source={_databasePath}");
        if (clearStoredFingerprint)
        {
            await connection.ExecuteAsync("UPDATE deck_queue SET retention_core_fingerprint = NULL WHERE deck_id = @deckId;", new { deckId });
        }
        var expectedFingerprint = DeckCategoryCacheWriter.ComputeCoreFingerprint(fetched);
        Assert.NotEqual(DeckCategoryCacheWriter.ComputeCoreFingerprint(baseline), expectedFingerprint);

        var refresh = await RefreshCategoryDeckAsync(repository, importer, session, deckId, fetched, start.AddHours(1));

        Assert.Equal(1, refresh.DecksUnchanged);
        Assert.Equal(expectedFingerprint, await connection.QuerySingleAsync<string?>(
            "SELECT retention_core_fingerprint FROM deck_queue WHERE deck_id = @deckId;", new { deckId }));
        await PruneCategoryDeckAsync(repository, connection, deckId);
        Assert.Equal(expectedFingerprint, await repository.GetRetentionCoreHashAsync(deckId));
        Assert.Equal(1, (await RefreshCategoryDeckAsync(repository, importer, session, deckId, fetched, start.AddHours(2))).DecksSkipped);
        Assert.Equal(DeckSkipReasons.Retention, await ReadSkipReasonAsync(deckId));
    }

    [Fact]
    public async Task RunAsync_TokenEntrySkipsCategoryFactsAndRepeatIsUnchanged()
    {
        const string deckId = "token-refresh";
        var repository = new CategoryKnowledgeRepository(_databasePath);
        var importer = new FakeDeckImporter();
        var session = CreateCategoryRefreshSession(repository, importer);
        var start = DateTimeOffset.Parse("2026-01-01T00:00:00Z");
        var token = new DeckEntry
        {
            Name = "Treasure",
            NormalizedName = "treasure",
            Category = "Ramp",
            Quantity = 1,
            Board = "maybeboard",
            IsNonDeckCard = true,
        };
        var entries = LegalCommanderDeck.Complete([CategoryEntry("Ramp"), token]);

        var first = await RefreshCategoryDeckAsync(repository, importer, session, deckId, entries, start);
        var second = await RefreshCategoryDeckAsync(repository, importer, session, deckId, entries, start.AddHours(1));

        Assert.Equal(1, first.DecksAdded);
        Assert.Equal(1, second.DecksUnchanged);
        Assert.Equal(new[] { "Ramp" }, await repository.GetCategoriesAsync("Sol Ring"));
        Assert.Empty(await repository.GetCategoriesAsync("Treasure"));
    }

    private static DeckEntry CategoryEntry(string category, IReadOnlyList<string>? labels = null, int quantity = 1)
        => new() { Name = "Sol Ring", NormalizedName = "sol ring", Category = category, CategoryLabels = labels, Quantity = quantity, Board = "mainboard" };

    private static ArchidektDeckCacheSession CreateCategoryRefreshSession(CategoryKnowledgeRepository repository, FakeDeckImporter importer)
        => new(repository, importer, new FakeRecentDecksImporter(), idlePollDelay: TimeSpan.FromMilliseconds(100), timeProvider: new AdvancingTimeProvider());

    private static async Task<ArchidektCacheRunResult> RefreshCategoryDeckAsync(CategoryKnowledgeRepository repository,
        FakeDeckImporter importer, ArchidektDeckCacheSession session, string deckId, List<DeckEntry> entries, DateTimeOffset updatedUtc)
    {
        importer.Results.Enqueue(new(entries, LegalCommanderDeck.Metadata(updatedUtc)));
        await repository.AddListingRowsAsync([new ArchidektListingDeck(deckId, updatedUtc)]);
        return await session.RunAsync(TimeSpan.FromSeconds(1));
    }

    private static async Task SeedLegacyCategoryDeckAsync(CategoryKnowledgeRepository repository,
        string deckId, List<DeckEntry> entries, DateTimeOffset updatedUtc)
    {
        // Why: these fixtures have no within-entry duplicates, so splitting alone reproduces their pre-T1 facts.
        await repository.AddDeckIdsAsync([deckId]);
        await DeckCategoryCacheWriter.ReplaceDeckEntriesAsync(repository, $"archidekt_live:{deckId}", entries,
            new DeckContentHashWrite(deckId, DeckCategoryCacheWriter.ComputeCanonicalHash(entries)));
        await repository.MarkDeckProcessedAsync(deckId, LegalCommanderDeck.CommanderName, skip: false, metadata: LegalCommanderDeck.Metadata(updatedUtc));
    }

    private static async Task PruneCategoryDeckAsync(CategoryKnowledgeRepository repository, SqliteConnection connection, string deckId)
    {
        var queueId = await connection.QuerySingleAsync<long>("SELECT id FROM deck_queue WHERE deck_id = @deckId;", new { deckId });
        Assert.Equal(1, await repository.RemoveStoredDecksAsync([(queueId, DeckSkipReasons.Retention)]));
    }

    private async Task AssertFreshDeckRejectedAsync(string deckId, List<DeckEntry> entries, ArchidektDeckMetadata? metadata, string expectedReason)
    {
        var result = await RunFreshDeckAsync(deckId, entries, metadata);

        Assert.Equal(expectedReason, await ReadSkipReasonAsync(deckId));
        Assert.Equal(0, await ReadScalarAsync($"SELECT COUNT(1) FROM sources WHERE source = 'archidekt_live:{deckId}';"));
        Assert.Equal(1, result.DecksSkipped);
        Assert.Equal(0, result.DecksAdded);
    }

    private async Task<ArchidektCacheRunResult> RunFreshDeckAsync(string deckId, List<DeckEntry> entries, ArchidektDeckMetadata? metadata)
    {
        var repository = new CategoryKnowledgeRepository(_databasePath);
        var importer = new FakeDeckImporter();
        importer.Results.Enqueue(new(entries, metadata));
        await repository.AddDeckIdsAsync([deckId]);
        return await new ArchidektDeckCacheSession(repository, importer, new FakeRecentDecksImporter(), idlePollDelay: TimeSpan.FromMilliseconds(100), timeProvider: new AdvancingTimeProvider()).RunAsync(TimeSpan.FromSeconds(1));
    }

    private async Task<int> ReadScalarAsync(string sql)
    {
        await using var connection = new SqliteConnection($"Data Source={_databasePath}");
        await connection.OpenAsync();
        var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    private async Task<string?> ReadSkipReasonAsync(string deckId)
    {
        await using var connection = new SqliteConnection($"Data Source={_databasePath}");
        await connection.OpenAsync();
        var command = connection.CreateCommand();
        command.CommandText = "SELECT skip_reason FROM deck_queue WHERE deck_id = $deckId;";
        command.Parameters.AddWithValue("$deckId", deckId);
        return await command.ExecuteScalarAsync() as string;
    }

    private async Task<DeckQueueRow> ReadDeckQueueRowAsync(string deckId)
    {
        await using var connection = new SqliteConnection($"Data Source={_databasePath}");
        await connection.OpenAsync();
        var command = connection.CreateCommand();
        command.CommandText = "SELECT content_hash, archidekt_edh_bracket, archidekt_deck_format, archidekt_theorycrafted, archidekt_created_utc, archidekt_updated_utc, archidekt_metadata_captured_utc FROM deck_queue WHERE deck_id = $deckId;";
        command.Parameters.AddWithValue("$deckId", deckId);
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        return new DeckQueueRow(reader.IsDBNull(0) ? null : reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetInt32(1), reader.IsDBNull(2) ? null : reader.GetInt32(2), reader.IsDBNull(3) ? null : reader.GetBoolean(3), reader.IsDBNull(4) ? null : DateTimeOffset.Parse(reader.GetString(4)), reader.IsDBNull(5) ? null : DateTimeOffset.Parse(reader.GetString(5)), reader.IsDBNull(6) ? null : DateTimeOffset.Parse(reader.GetString(6)));
    }

    private async Task<bool> IsDeckSkippedAsync(string deckId)
    {
        await using var connection = new SqliteConnection($"Data Source={_databasePath}");
        await connection.OpenAsync();
        var command = connection.CreateCommand();
        command.CommandText = "SELECT skipped FROM deck_queue WHERE deck_id = $deckId;";
        command.Parameters.AddWithValue("$deckId", deckId);
        return Convert.ToBoolean(await command.ExecuteScalarAsync());
    }

    private async Task<bool> IsDeckProcessedAsync(string deckId)
    {
        await using var connection = new SqliteConnection($"Data Source={_databasePath}");
        await connection.OpenAsync();
        var command = connection.CreateCommand();
        command.CommandText = "SELECT processed FROM deck_queue WHERE deck_id = $deckId;";
        command.Parameters.AddWithValue("$deckId", deckId);
        return Convert.ToBoolean(await command.ExecuteScalarAsync());
    }

    private sealed record DeckQueueRow(string? ContentHash, int? EdhBracket, int? DeckFormat, bool? Theorycrafted, DateTimeOffset? CreatedUtc, DateTimeOffset? UpdatedUtc, DateTimeOffset? CapturedUtc);

    private static ArchidektDeckMetadata CreateMetadata(DateTimeOffset updatedUtc)
        => new(null, null, null, null, updatedUtc, updatedUtc);

    /// <summary>
    /// Invokes the handler synchronously on the calling thread (unlike <see cref="Progress{T}"/>,
    /// which posts asynchronously), so the test can react to each progress tick in-order and stop the
    /// run deterministically rather than on a wall clock.
    /// </summary>
    private sealed class SynchronousProgress<T> : IProgress<T>
    {
        private readonly Action<T> _handler;

        public SynchronousProgress(Action<T> handler) => _handler = handler;

        public void Report(T value) => _handler(value);
    }

    private sealed class FakeDeckImporter : IArchidektDeckImporter
    {
        public int ImportCalls { get; private set; }

        public List<string> ImportedDeckIds { get; } = new();

        public ArchidektDeckMetadata? Metadata { get; set; }

        public Queue<ArchidektDeckImportResult> Results { get; } = new();

        public Exception? Exception { get; set; }

        public Task<List<DeckEntry>> ImportAsync(string urlOrDeckId, CancellationToken cancellationToken = default)
        {
            ImportCalls++;
            ImportedDeckIds.Add(urlOrDeckId);
            var entries = LegalCommanderDeck.Complete(new List<DeckEntry>
            {
                new()
                {
                    Name = $"Card {urlOrDeckId}",
                    NormalizedName = CardNormalizer.Normalize($"Card {urlOrDeckId}"),
                    Quantity = 1,
                    Board = "mainboard",
                    Category = "Ramp"
                }
            });
            LegalCommanderDeck.AssertLegal(entries, LegalCommanderDeck.ForceCommanderFormat(Metadata));
            return Task.FromResult(entries);
        }

        public async Task<ArchidektDeckImportResult> ImportWithMetadataAsync(string urlOrDeckId, CancellationToken cancellationToken = default)
        {
            if (Exception is not null)
            {
                throw Exception;
            }

            if (Results.Count > 0)
            {
                return Results.Dequeue();
            }

            var entries = await ImportAsync(urlOrDeckId, cancellationToken);
            var metadata = LegalCommanderDeck.ForceCommanderFormat(Metadata);
            LegalCommanderDeck.AssertLegal(entries, metadata);
            return new(entries, metadata);
        }
    }

    private sealed class FakeRecentDecksImporter : IArchidektRecentDecksImporter
    {
        public int Calls { get; private set; }

        public Task<IReadOnlyList<string>> ImportRecentDeckIdsAsync(int count, CancellationToken cancellationToken = default)
            => throw new NotSupportedException("The bulk session must call ImportRecentListingPageAsync.");

        public Task<IReadOnlyList<string>> ImportRecentDeckIdsAsync(int count, int startPage, CancellationToken cancellationToken = default)
            => throw new NotSupportedException("The bulk session must call ImportRecentListingPageAsync.");

        public Task<IReadOnlyList<string>> ImportRecentDeckIdsPageAsync(int page, CancellationToken cancellationToken = default)
            => throw new NotSupportedException("The bulk session must call ImportRecentListingPageAsync.");

        public Task<IReadOnlyList<ArchidektListingDeck>> ImportRecentListingPageAsync(int page, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult<IReadOnlyList<ArchidektListingDeck>>(Array.Empty<ArchidektListingDeck>());
        }
    }

    private sealed class AdvancingTimeProvider : TimeProvider
    {
        private long _timestamp;
        private int _timestampReadsSinceAdvance;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp()
        {
            var reads = Interlocked.Increment(ref _timestampReadsSinceAdvance);
            // Why: a tight idle loop must fail instead of hanging when no timer advances fake time.
            if (reads > 10_000)
            {
                throw new InvalidOperationException($"tight loop: time read {reads} times without advancing");
            }

            return Interlocked.Read(ref _timestamp);
        }

        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch + TimeSpan.FromTicks(GetTimestamp());

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new FakeTimer(this, callback, state);
            timer.Change(dueTime, period);
            return timer;
        }

        private void Advance(TimeSpan delay)
        {
            if (delay != Timeout.InfiniteTimeSpan)
            {
                Interlocked.Add(ref _timestamp, delay.Ticks);
                Interlocked.Exchange(ref _timestampReadsSinceAdvance, 0);
            }
        }

        private sealed class FakeTimer : ITimer
        {
            private readonly TimerCallback _callback;
            private readonly AdvancingTimeProvider _timeProvider;
            private readonly object? _state;

            public FakeTimer(AdvancingTimeProvider timeProvider, TimerCallback callback, object? state)
            {
                _timeProvider = timeProvider;
                _callback = callback;
                _state = state;
            }

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                _timeProvider.Advance(dueTime);
                if (dueTime != Timeout.InfiniteTimeSpan)
                {
                    ThreadPool.QueueUserWorkItem(_ => _callback(_state));
                }

                return true;
            }

            public void Dispose()
            {
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// Returns sticky listing rows while recording each bulk listing-page request.
    /// </summary>
    private sealed class FakeListingRecentDecksImporter : IArchidektRecentDecksImporter
    {
        public IReadOnlyList<ArchidektListingDeck> PageOneRows { get; set; } = Array.Empty<ArchidektListingDeck>();

        public IReadOnlyList<ArchidektListingDeck> DeepPageRows { get; set; } = Array.Empty<ArchidektListingDeck>();

        public List<int> RequestedPages { get; } = new();

        public Task<IReadOnlyList<string>> ImportRecentDeckIdsAsync(int count, CancellationToken cancellationToken = default)
            => throw new NotSupportedException("The bulk session must call ImportRecentListingPageAsync.");

        public Task<IReadOnlyList<string>> ImportRecentDeckIdsAsync(int count, int startPage, CancellationToken cancellationToken = default)
            => throw new NotSupportedException("The bulk session must call ImportRecentListingPageAsync.");

        public Task<IReadOnlyList<string>> ImportRecentDeckIdsPageAsync(int page, CancellationToken cancellationToken = default)
            => throw new NotSupportedException("The bulk session must call ImportRecentListingPageAsync.");

        public Task<IReadOnlyList<ArchidektListingDeck>> ImportRecentListingPageAsync(int page, CancellationToken cancellationToken = default)
        {
            RequestedPages.Add(page);
            return Task.FromResult(page == 1 ? PageOneRows : DeepPageRows);
        }
    }

    private sealed class ThrowingRateLimitedDeckImporter : IArchidektDeckImporter
    {
        private readonly List<string> _attemptedDeckIds = new();

        public IReadOnlyList<string> AttemptedDeckIds => _attemptedDeckIds;

        public Task<List<DeckEntry>> ImportAsync(string urlOrDeckId, CancellationToken cancellationToken = default)
        {
            _attemptedDeckIds.Add(urlOrDeckId);
            if (urlOrDeckId.Contains("rate-limited", StringComparison.Ordinal))
            {
                throw new ArchidektRateLimitedException("Simulated Archidekt rate limit.", TimeSpan.FromSeconds(120));
            }

            return Task.FromResult(LegalCommanderDeck.Complete(new List<DeckEntry>
            {
                new()
                {
                    Name = $"Card {urlOrDeckId}",
                    NormalizedName = CardNormalizer.Normalize($"Card {urlOrDeckId}"),
                    Quantity = 1,
                    Board = "mainboard",
                    Category = "Ramp"
                }
            }));
        }

        public async Task<ArchidektDeckImportResult> ImportWithMetadataAsync(string urlOrDeckId, CancellationToken cancellationToken = default)
            => new(await ImportAsync(urlOrDeckId, cancellationToken), LegalCommanderDeck.ForceCommanderFormat(null));
    }

    private sealed class ThrowingTransientDeckImporter : IArchidektDeckImporter
    {
        private readonly List<string> _attemptedDeckIds = new();

        public IReadOnlyList<string> AttemptedDeckIds => _attemptedDeckIds;

        public Task<List<DeckEntry>> ImportAsync(string urlOrDeckId, CancellationToken cancellationToken = default)
        {
            _attemptedDeckIds.Add(urlOrDeckId);
            throw new ArchidektTransientFailureException("Simulated transient Archidekt failure.");
        }

        public Task<ArchidektDeckImportResult> ImportWithMetadataAsync(string urlOrDeckId, CancellationToken cancellationToken = default)
        {
            _attemptedDeckIds.Add(urlOrDeckId);
            throw new ArchidektTransientFailureException("Simulated transient Archidekt failure.");
        }
    }

    /// <summary>
    /// Exception-injection double that fails only IDs marked transient.
    /// </summary>
    private sealed class ThrowingTransientOnMarkedDeckImporter : IArchidektDeckImporter
    {
        private readonly FakeDeckImporter _inner = new();
        private readonly List<string> _attemptedDeckIds = [];

        public IReadOnlyList<string> AttemptedDeckIds => _attemptedDeckIds;

        public async Task<List<DeckEntry>> ImportAsync(string urlOrDeckId, CancellationToken cancellationToken = default)
        {
            _attemptedDeckIds.Add(urlOrDeckId);
            if (urlOrDeckId.Contains("transient", StringComparison.Ordinal))
            {
                throw new ArchidektTransientFailureException("Simulated transient Archidekt failure.");
            }

            return await _inner.ImportAsync(urlOrDeckId, cancellationToken);
        }

        public async Task<ArchidektDeckImportResult> ImportWithMetadataAsync(string urlOrDeckId, CancellationToken cancellationToken = default)
        {
            _attemptedDeckIds.Add(urlOrDeckId);
            if (urlOrDeckId.Contains("transient", StringComparison.Ordinal))
            {
                throw new ArchidektTransientFailureException("Simulated transient Archidekt failure.");
            }

            return await _inner.ImportWithMetadataAsync(urlOrDeckId, cancellationToken);
        }
    }

    private sealed class RecordingRecentDecksImporter : IArchidektRecentDecksImporter
    {
        public List<int> RequestedPages { get; } = new();

        public Task<IReadOnlyList<string>> ImportRecentDeckIdsAsync(int count, CancellationToken cancellationToken = default)
            => throw new NotSupportedException("The bulk session must call ImportRecentListingPageAsync.");

        public Task<IReadOnlyList<string>> ImportRecentDeckIdsAsync(int count, int startPage, CancellationToken cancellationToken = default)
            => throw new NotSupportedException("The bulk session must call ImportRecentListingPageAsync.");

        public Task<IReadOnlyList<string>> ImportRecentDeckIdsPageAsync(int page, CancellationToken cancellationToken = default)
            => throw new NotSupportedException("The bulk session must call ImportRecentListingPageAsync.");

        public Task<IReadOnlyList<ArchidektListingDeck>> ImportRecentListingPageAsync(int page, CancellationToken cancellationToken = default)
        {
            RequestedPages.Add(page);
            return Task.FromResult<IReadOnlyList<ArchidektListingDeck>>(page > 1 ? new[] { new ArchidektListingDeck("discovered-deck", null) } : Array.Empty<ArchidektListingDeck>());
        }
    }

    private sealed class ImportOnlyDeckImporter : IArchidektDeckImporter
    {
        public Task<List<DeckEntry>> ImportAsync(string urlOrDeckId, CancellationToken cancellationToken = default)
            => Task.FromResult(new List<DeckEntry>());
    }

    private sealed class UnexpectedFailureDeckImporter : IArchidektDeckImporter
    {
        public Task<List<DeckEntry>> ImportAsync(string urlOrDeckId, CancellationToken cancellationToken = default)
            => throw new Exception("Simulated unexpected deck failure.");

        public Task<ArchidektDeckImportResult> ImportWithMetadataAsync(string urlOrDeckId, CancellationToken cancellationToken = default)
            => throw new Exception("Simulated unexpected deck failure.");
    }

    private sealed class SelectiveFailureDeckImporter : IArchidektDeckImporter
    {
        public Task<List<DeckEntry>> ImportAsync(string urlOrDeckId, CancellationToken cancellationToken = default)
            => urlOrDeckId.StartsWith("unexpected", StringComparison.Ordinal)
                ? throw new Exception("unexpected")
                : urlOrDeckId.StartsWith("expected-skip", StringComparison.Ordinal)
                    ? throw new HttpRequestException("expected skip")
                    : Task.FromResult(LegalCommanderDeck.Complete([]));

        public async Task<ArchidektDeckImportResult> ImportWithMetadataAsync(string urlOrDeckId, CancellationToken cancellationToken = default)
        {
            var entries = await ImportAsync(urlOrDeckId, cancellationToken);
            var metadata = LegalCommanderDeck.Metadata();
            LegalCommanderDeck.AssertLegal(entries, metadata);
            return new(entries, metadata);
        }
    }

    /// <summary>
    /// Exception-injection double that throws <see cref="HttpRequestException"/> on every import call;
    /// used to test that <see cref="ArchidektDeckCacheSession"/> handles Archidekt fetch failures gracefully.
    /// </summary>
    private sealed class ThrowingRecentDecksImporter : IArchidektRecentDecksImporter
    {
        private readonly Func<Exception> _exceptionFactory;
        private int _calls;

        // Why: keeping one fake keeps the implementer census that 06-05 relies on.
        public ThrowingRecentDecksImporter(Func<Exception>? exceptionFactory = null)
        {
            _exceptionFactory = exceptionFactory ?? (() => new HttpRequestException("Simulated Archidekt recent deck failure."));
        }

        public int Calls => _calls;

        public Task<IReadOnlyList<string>> ImportRecentDeckIdsAsync(int count, CancellationToken cancellationToken = default)
            => throw new NotSupportedException("The bulk session must call ImportRecentListingPageAsync.");

        public Task<IReadOnlyList<string>> ImportRecentDeckIdsAsync(int count, int startPage, CancellationToken cancellationToken = default)
            => throw new NotSupportedException("The bulk session must call ImportRecentListingPageAsync.");

        public Task<IReadOnlyList<string>> ImportRecentDeckIdsPageAsync(int page, CancellationToken cancellationToken = default)
            => throw new NotSupportedException("The bulk session must call ImportRecentListingPageAsync.");

        public Task<IReadOnlyList<ArchidektListingDeck>> ImportRecentListingPageAsync(int page, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _calls);
            throw _exceptionFactory();
        }

        private Task<IReadOnlyList<string>> Throw()
        {
            Interlocked.Increment(ref _calls);
            throw _exceptionFactory();
        }
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDirectory))
            {
                Directory.Delete(_tempDirectory, recursive: true);
            }
        }
        catch
        {
            // ignored
        }
    }
}
