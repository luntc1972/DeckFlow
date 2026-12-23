using DeckFlow.Web.Services;
using DeckFlow.Core.Content;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Knowledge.MeasuredStyleExtraction;
using DeckFlow.Core.Models;
using DeckFlow.Studio.Services.CreatorStyle;
using DeckFlow.Studio.Tests;
using DeckFlow.Web.Tests;
using DeckFlow.Web.Tests.TestDoubles;
using Microsoft.Data.Sqlite;
using RestSharp;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using Xunit;

namespace DeckFlow.Studio.Tests.Services.CreatorStyle;

/// <summary>
/// Tests for <see cref="CreatorProfileDeckCrawler"/>.
/// </summary>
public sealed class CreatorProfileDeckCrawlerTests
{
    [Fact]
    public async Task CrawlAsync_HappyPath_ResolvesListsImportsAndMapsFolderWeight()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await CreateHarnessAsync();
        await harness.ProfileStore.UpsertAsync(new CreatorProfileSource
        {
            Slug = "snail",
            Platform = "archidekt",
            ProfileUsername = "snail",
            FolderWeights = new Dictionary<int, double> { [42] = 0.25 },
            UpdatedUtc = now
        });

        var ownerClient = new CountingOwnerClient
        {
            ResolvedUsername = "snail",
            DeckSummaries =
            [
                new ArchidektDeckSummary
                {
                    Id = "deck-1",
                    Name = "Deck One",
                    Size = 100,
                    ParentFolderId = 42,
                    ParentFolderName = "Budget"
                }
            ]
        };
        var importer = new CountingDeckImporter();
        importer.Decks["deck-1"] = [MainboardEntry("Sol Ring"), CommanderEntry("Atraxa, Praetors' Voice")];
        var sut = CreateCrawler(harness, ownerClient, importer, now);

        var samples = await sut.CrawlAsync("snail");

        var sample = Assert.Single(samples);
        Assert.Equal("deck-1", sample.DeckId);
        Assert.Equal(2, sample.CardCount);
        Assert.Equal(42, sample.FolderId);
        Assert.Equal("Budget", sample.FolderName);
        Assert.Equal(0.25, sample.FolderWeight);
        Assert.Equal("ok", sample.ConfidenceMarker);
        Assert.Equal(2, sample.Entries.Count);
        Assert.Equal(1, ownerClient.ResolveUsernameCalls);
        Assert.Equal(1, ownerClient.ListDeckSummariesCalls);
        Assert.Equal(1, importer.ImportCalls);
    }

    [Fact]
    public async Task CrawlAsync_DropsOversizedDecksBeforeImport()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now);

        var ownerClient = new CountingOwnerClient
        {
            ResolvedUsername = "snail",
            DeckSummaries =
            [
                new ArchidektDeckSummary
                {
                    Id = "too-big",
                    Name = "Too Big",
                    Size = 106,
                    ParentFolderId = 1,
                    ParentFolderName = "Current"
                },
                new ArchidektDeckSummary
                {
                    Id = "good",
                    Name = "Good",
                    Size = 100,
                    ParentFolderId = 1,
                    ParentFolderName = "Current"
                }
            ]
        };
        var importer = new CountingDeckImporter();
        importer.Decks["good"] = [MainboardEntry("Arcane Signet")];
        var sut = CreateCrawler(harness, ownerClient, importer, now);

        var samples = await sut.CrawlAsync("snail");

        var sample = Assert.Single(samples);
        Assert.Equal("good", sample.DeckId);
        Assert.Equal(1, importer.ImportCalls);
        Assert.DoesNotContain("too-big", importer.ImportedDeckIds);
    }

    [Theory]
    [InlineData("archidekt", 100)]
    [InlineData("moxfield", 110)]
    public async Task CrawlAsync_WarmCacheWithOptionalBoards_MeasuresOnlyCommanderAndMainboard(string platform, int cachedSize)
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now, platform, lastCrawledUtc: now.AddMinutes(-5));
        var cachedUtc = now.AddMinutes(-10);
        await harness.CacheStore.UpsertAsync(new CreatorDeckCacheEntry
        {
            CreatorSlug = "snail",
            DeckId = "legacy-1",
            ContentHash = "v2:all-board-hash",
            Size = cachedSize,
            ConfidenceMarker = "cached",
            Entries =
            [
                CommanderEntry("Atraxa"),
                new DeckEntry { Name = "Rat Colony", NormalizedName = "rat colony", Quantity = 99, Board = "mainboard" },
                new DeckEntry { Name = "Island", NormalizedName = "island", Quantity = 10, Board = "maybeboard" }
            ],
            CachedUtc = cachedUtc
        });
        var ownerClient = new CountingOwnerClient();
        var importer = new CountingDeckImporter();
        var moxfieldOwnerClient = new CountingMoxfieldOwnerClient();
        var moxfieldImporter = new CountingMoxfieldDeckImporter();

        var samples = await CreateCrawler(harness, ownerClient, importer, now, moxfieldOwnerClient, moxfieldImporter)
            .CrawlAsync("snail");

        var sample = Assert.Single(samples);
        Assert.Equal(100, sample.CardCount);
        Assert.Equal(100, sample.Entries.Sum(entry => entry.Quantity));
        Assert.All(sample.Entries, entry => Assert.Contains(entry.Board, new[] { "commander", "mainboard" }));
        Assert.Single(StapleStripper.FilterOversized(samples));
        Assert.Equal(0, ownerClient.ResolveUsernameCalls);
        Assert.Equal(0, ownerClient.ListDeckSummariesCalls);
        Assert.Equal(0, importer.ImportCalls);
        Assert.Equal(0, moxfieldOwnerClient.ListCalls);
        Assert.Empty(moxfieldImporter.ImportedDeckIds);
        var cached = Assert.Single(await harness.CacheStore.GetByCreatorAsync("snail"));
        Assert.Equal(cachedSize, cached.Size);
        Assert.Equal(cachedUtc, cached.CachedUtc);
        Assert.Equal("v2:all-board-hash", cached.ContentHash);
        Assert.Equal(110, cached.Entries.Sum(entry => entry.Quantity));
        Assert.Contains(cached.Entries, entry => entry.Board == "maybeboard");
    }

    [Fact]
    public async Task CrawlAsync_WarmCacheWithinWindow_ReturnsFullyPopulatedSamplesWithZeroArchidektCalls()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await CreateHarnessAsync();
        await harness.ProfileStore.UpsertAsync(new CreatorProfileSource
        {
            Slug = "snail",
            Platform = "archidekt",
            ProfileUsername = "snail",
            FolderWeights = new Dictionary<int, double> { [5] = 0.5 },
            LastCrawledUtc = now.AddMinutes(-5),
            UpdatedUtc = now
        });
        await harness.CacheStore.UpsertAsync(new CreatorDeckCacheEntry
        {
            CreatorSlug = "snail",
            DeckId = "cached-1",
            ContentHash = "v2:hash-1",
            FolderId = 5,
            FolderName = "Budget",
            Size = 100,
            ConfidenceMarker = "cached",
            Entries = [MainboardEntry("Command Tower"), MainboardEntry("Sol Ring")],
            CachedUtc = now.AddMinutes(-10)
        });

        var ownerClient = new CountingOwnerClient
        {
            ResolvedUsername = "snail"
        };
        var importer = new CountingDeckImporter();
        var sut = CreateCrawler(harness, ownerClient, importer, now);

        var samples = await sut.CrawlAsync("snail");

        var sample = Assert.Single(samples);
        Assert.Equal("cached-1", sample.DeckId);
        Assert.Equal("Budget", sample.FolderName);
        Assert.Equal(0.5, sample.FolderWeight);
        Assert.Equal("cached", sample.ConfidenceMarker);
        Assert.Equal(2, sample.Entries.Count);
        Assert.Equal("Command Tower", sample.Entries[0].Name);
        Assert.Equal(0, ownerClient.ResolveUsernameCalls);
        Assert.Equal(0, ownerClient.ListDeckSummariesCalls);
        Assert.Equal(0, importer.ImportCalls);
    }

    [Fact]
    public async Task CrawlAsync_ExpiredWindow_ReenumeratesButReusesPerDeckCacheAndRestampsFreshness()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await CreateHarnessAsync();
        await harness.ProfileStore.UpsertAsync(new CreatorProfileSource
        {
            Slug = "snail",
            Platform = "archidekt",
            ProfileUsername = "snail",
            FolderWeights = new Dictionary<int, double> { [1] = 1.0 },
            LastCrawledUtc = now.AddDays(-2),
            UpdatedUtc = now.AddDays(-2)
        });
        await harness.CacheStore.UpsertAsync(new CreatorDeckCacheEntry
        {
            CreatorSlug = "snail",
            DeckId = "cached-1",
            ContentHash = "v2:hash-1",
            FolderId = 1,
            FolderName = "Current",
            Size = 100,
            ConfidenceMarker = "cached",
            Entries = [MainboardEntry("Swords to Plowshares")],
            CachedUtc = now.AddDays(-2)
        });

        var ownerClient = new CountingOwnerClient
        {
            ResolvedUsername = "snail",
            DeckSummaries =
            [
                new ArchidektDeckSummary
                {
                    Id = "cached-1",
                    Name = "Cached",
                    Size = 100,
                    ParentFolderId = 1,
                    ParentFolderName = "Current"
                }
            ]
        };
        var importer = new CountingDeckImporter();
        var sut = CreateCrawler(harness, ownerClient, importer, now);

        var samples = await sut.CrawlAsync("snail");
        var refreshed = await harness.ProfileStore.GetBySlugAsync("snail");

        var sample = Assert.Single(samples);
        Assert.Equal("cached-1", sample.DeckId);
        Assert.Equal(1, ownerClient.ResolveUsernameCalls);
        Assert.Equal(1, ownerClient.ListDeckSummariesCalls);
        Assert.Equal(0, importer.ImportCalls);
        Assert.Equal(now, refreshed?.LastCrawledUtc);
    }

    [Theory]
    [InlineData("archidekt", true)]
    [InlineData("archidekt", false)]
    [InlineData("moxfield", true)]
    [InlineData("moxfield", false)]
    public async Task CrawlAsync_PreviousFormatRefetchesDeckAndThenHitsCache(string platform, bool warmCreator)
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now, platform,
            lastCrawledUtc: warmCreator ? now.AddMinutes(-5) : now.AddDays(-2));
        var legacyEntry = MainboardEntry("Mystic Remora") with { Category = "Draw, ramp" };
        await harness.CacheStore.UpsertAsync(new CreatorDeckCacheEntry
        {
            CreatorSlug = "snail",
            DeckId = "cached-1",
            ContentHash = "pre-t1",
            Size = 1,
            ConfidenceMarker = "cached",
            Entries = [legacyEntry],
            CachedUtc = now.AddDays(-3)
        });
        var ownerClient = new CountingOwnerClient
        {
            ResolvedUsername = "snail",
            DeckSummaries = [new() { Id = "cached-1", Name = "Cached", Size = 100 }]
        };
        var importer = new CountingDeckImporter();
        var importedEntry = legacyEntry with { CategoryLabels = ["Draw, ramp"] };
        importer.Decks["cached-1"] = [importedEntry];
        var moxfieldOwnerClient = new CountingMoxfieldOwnerClient { Decks = [MoxfieldSummary("cached-1")] };
        var moxfieldImporter = new CountingMoxfieldDeckImporter();
        moxfieldImporter.Decks["cached-1"] = [importedEntry];
        var crawler = CreateCrawler(harness, ownerClient, importer, now, moxfieldOwnerClient, moxfieldImporter);

        var samples = await crawler.CrawlAsync("snail");

        Assert.Equal(1, ownerClient.ListDeckSummariesCalls + moxfieldOwnerClient.ListCalls);
        Assert.Equal(1, importer.ImportCalls + moxfieldImporter.ImportedDeckIds.Count);
        Assert.Equal(new[] { "Draw, ramp" }, Assert.Single(Assert.Single(samples).Entries).CategoryLabels!);
        var cached = Assert.Single(await harness.CacheStore.GetByCreatorAsync("snail"));
        Assert.Equal(new[] { "Draw, ramp" }, Assert.Single(cached.Entries).CategoryLabels!);
        Assert.NotEqual("pre-t1", cached.ContentHash);

        var warmSamples = await crawler.CrawlAsync("snail");

        Assert.Equal(1, ownerClient.ListDeckSummariesCalls + moxfieldOwnerClient.ListCalls);
        Assert.Equal(1, importer.ImportCalls + moxfieldImporter.ImportedDeckIds.Count);
        Assert.Equal(new[] { "Draw, ramp" }, Assert.Single(Assert.Single(warmSamples).Entries).CategoryLabels!);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CrawlAsync_ArchidektIneligibleLegacyRow_DoesNotPreventNextWarmCacheHit(bool isListedOversized)
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now, lastCrawledUtc: now.AddMinutes(-5));
        var legacyEntry = new CreatorDeckCacheEntry
        {
            CreatorSlug = "snail",
            DeckId = "eligible",
            ContentHash = "pre-t1",
            Size = 1,
            ConfidenceMarker = "cached",
            Entries = [MainboardEntry("Mystic Remora")],
            CachedUtc = now.AddDays(-3)
        };
        await harness.CacheStore.UpsertAsync(legacyEntry);
        await harness.CacheStore.UpsertAsync(legacyEntry with { DeckId = "stale" });
        var eligible = new ArchidektDeckSummary { Id = "eligible", Name = "Eligible", Size = 100 };
        var oversized = new ArchidektDeckSummary { Id = "stale", Name = "Oversized", Size = StapleStripper.MaxDeckSize + 1 };
        var ownerClient = new CountingOwnerClient
        {
            ResolvedUsername = "snail",
            DeckSummaries = isListedOversized ? [eligible, oversized] : [eligible]
        };
        var importer = new CountingDeckImporter();
        importer.Decks["eligible"] = [MainboardEntry("Mystic Remora") with { CategoryLabels = ["Draw"] }];
        var crawler = CreateCrawler(harness, ownerClient, importer, now);

        var samples = await crawler.CrawlAsync("snail");
        Assert.Equal("eligible", Assert.Single(samples).DeckId);
        Assert.Equal(1, ownerClient.ListDeckSummariesCalls);
        Assert.Equal(1, importer.ImportCalls);

        var warmSamples = await crawler.CrawlAsync("snail");

        Assert.Equal(1, ownerClient.ResolveUsernameCalls);
        Assert.Equal(1, ownerClient.ListDeckSummariesCalls);
        Assert.Equal(1, importer.ImportCalls);
        Assert.Equal("eligible", Assert.Single(warmSamples).DeckId);
        Assert.Equal("eligible", Assert.Single(await harness.CacheStore.GetByCreatorAsync("snail")).DeckId);
    }

    [Fact]
    public async Task CrawlAsync_ForceRefreshUpdatesHashWhenOnlyStructuredLabelsChange()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now);
        var entry = MainboardEntry("Mystic Remora") with { Category = "Draw, Ramp", CategoryLabels = ["Draw, Ramp"] };
        var ownerClient = new CountingOwnerClient
        {
            ResolvedUsername = "snail",
            DeckSummaries = [new() { Id = "cached-1", Name = "Cached", Size = 100 }]
        };
        var importer = new CountingDeckImporter();
        importer.Decks["cached-1"] = [entry];
        var crawler = CreateCrawler(harness, ownerClient, importer, now);
        await crawler.CrawlAsync("snail");
        var original = Assert.Single(await harness.CacheStore.GetByCreatorAsync("snail"));
        importer.Decks["cached-1"] = [entry with { CategoryLabels = ["Draw", "Ramp"] }];

        var samples = await crawler.CrawlAsync("snail", forceRefresh: true);

        var updated = Assert.Single(await harness.CacheStore.GetByCreatorAsync("snail"));
        Assert.NotEqual(original.ContentHash, updated.ContentHash);
        Assert.Equal(entry.Category, Assert.Single(updated.Entries).Category);
        Assert.Equal(new[] { "Draw", "Ramp" }, Assert.Single(Assert.Single(samples).Entries).CategoryLabels!);
    }

    [Fact]
    public async Task CrawlAsync_ForceRefreshBypassesWarmCache()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await CreateHarnessAsync();
        await harness.ProfileStore.UpsertAsync(new CreatorProfileSource
        {
            Slug = "snail",
            Platform = "archidekt",
            ProfileUsername = "snail",
            LastCrawledUtc = now.AddMinutes(-5),
            UpdatedUtc = now
        });
        await harness.CacheStore.UpsertAsync(new CreatorDeckCacheEntry
        {
            CreatorSlug = "snail",
            DeckId = "cached-1",
            ContentHash = "v2:hash-1",
            FolderId = 1,
            FolderName = "Current",
            Size = 100,
            ConfidenceMarker = "cached",
            Entries = [MainboardEntry("Mystic Remora")],
            CachedUtc = now
        });

        var ownerClient = new CountingOwnerClient
        {
            ResolvedUsername = "snail",
            DeckSummaries =
            [
                new ArchidektDeckSummary
                {
                    Id = "cached-1",
                    Name = "Cached",
                    Size = 100,
                    ParentFolderId = 1,
                    ParentFolderName = "Current"
                }
            ]
        };
        var importer = new CountingDeckImporter();
        importer.Decks["cached-1"] = [MainboardEntry("Rhystic Study")];
        var sut = CreateCrawler(harness, ownerClient, importer, now);

        var samples = await sut.CrawlAsync("snail", forceRefresh: true);

        Assert.Equal(1, ownerClient.ListDeckSummariesCalls);
        Assert.Equal(1, importer.ImportCalls);
        Assert.Equal("rhystic study", samples.Single().Entries.Single().NormalizedName);
    }

    [Fact]
    public async Task CrawlAsync_ForceRefreshWithUnchangedHash_ReusesCachedRowWithoutUpsert()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now);
        var entries = new List<DeckEntry> { MainboardEntry("Mystic Remora") };
        var ownerClient = new CountingOwnerClient
        {
            ResolvedUsername = "snail",
            DeckSummaries = [new() { Id = "cached-1", Name = "Cached", Size = 100 }]
        };
        var importer = new CountingDeckImporter();
        importer.Decks["cached-1"] = entries;

        await CreateCrawler(harness, ownerClient, importer, now).CrawlAsync("snail", forceRefresh: true);
        var firstCached = (await harness.CacheStore.GetByCreatorAsync("snail")).Single();
        importer.Decks["cached-1"] = [.. firstCached.Entries];
        await CreateCrawler(harness, ownerClient, importer, now.AddHours(1)).CrawlAsync("snail", forceRefresh: true);

        var cached = (await harness.CacheStore.GetByCreatorAsync("snail")).Single();
        Assert.Equal(2, importer.ImportCalls);
        Assert.Equal(now, cached.CachedUtc);
    }

    [Fact]
    public async Task CrawlAsync_ListDeckSummariesFails_DoesNotRestampFreshness()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now);
        var ownerClient = new CountingOwnerClient
        {
            ResolvedUsername = "snail",
            DeckListResult = new ArchidektDeckListResult
            {
                Decks = [],
                HasUpstreamFailure = true
            }
        };

        await CreateCrawler(harness, ownerClient, new CountingDeckImporter(), now).CrawlAsync("snail");

        var source = await harness.ProfileStore.GetBySlugAsync("snail");
        Assert.Null(source!.LastCrawledUtc);
    }

    [Fact]
    public async Task CrawlAsync_UsesManualUrlFallbackWhenResolveReturnsNull()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await CreateHarnessAsync();
        await harness.ProfileStore.UpsertAsync(new CreatorProfileSource
        {
            Slug = "snail",
            Platform = "archidekt",
            ProfileUsername = "not-found",
            ProfileUrl = "https://archidekt.com/u/fallback-user/",
            UpdatedUtc = now
        });

        var ownerClient = new CountingOwnerClient
        {
            ResolvedUsername = null,
            DeckSummaries =
            [
                new ArchidektDeckSummary
                {
                    Id = "deck-1",
                    Name = "Deck One",
                    Size = 100,
                    ParentFolderId = 1,
                    ParentFolderName = "Current"
                }
            ]
        };
        var importer = new CountingDeckImporter();
        importer.Decks["deck-1"] = [MainboardEntry("Counterspell")];
        var sut = CreateCrawler(harness, ownerClient, importer, now);

        var samples = await sut.CrawlAsync("snail");

        Assert.Single(samples);
        Assert.Equal("fallback-user", ownerClient.LastListUsername);
        Assert.Equal(1, ownerClient.ResolveUsernameCalls);
        Assert.Equal(1, ownerClient.ListDeckSummariesCalls);
        Assert.Equal(1, importer.ImportCalls);
    }

    [Theory]
    [InlineData("moxfield")]
    [InlineData("Moxfield")]
    [InlineData(" MOXFIELD ")]
    public async Task CrawlAsync_MoxfieldPlatform_RoutesToMoxfieldClientsWithZeroArchidektCalls(string platform)
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now, platform);
        var moxfieldOwnerClient = new CountingMoxfieldOwnerClient { Decks = [MoxfieldSummary("mox-1")] };
        var moxfieldImporter = new CountingMoxfieldDeckImporter();
        moxfieldImporter.Decks["mox-1"] = [MainboardEntry("Sol Ring"), CommanderEntry("Atraxa, Praetors' Voice")];
        var ownerClient = new CountingOwnerClient { ResolvedUsername = "snail" };
        var importer = new CountingDeckImporter();

        var samples = await CreateCrawler(harness, ownerClient, importer, now, moxfieldOwnerClient, moxfieldImporter).CrawlAsync("snail");

        var sample = Assert.Single(samples);
        Assert.Equal("mox-1", sample.DeckId);
        Assert.Equal(2, sample.CardCount);
        Assert.Null(sample.FolderId);
        Assert.Null(sample.FolderName);
        Assert.Equal(1.0, sample.FolderWeight);
        Assert.Equal("ok", sample.ConfidenceMarker);
        Assert.Equal(1, moxfieldOwnerClient.ListCalls);
        Assert.Equal("snail", moxfieldOwnerClient.LastListUsername);
        Assert.Equal(["mox-1"], moxfieldImporter.ImportedDeckIds);
        Assert.Equal(0, ownerClient.ResolveUsernameCalls);
        Assert.Equal(0, ownerClient.ListDeckSummariesCalls);
        Assert.Equal(0, importer.ImportCalls);
        Assert.Equal(now, (await harness.ProfileStore.GetBySlugAsync("snail"))!.LastCrawledUtc);
    }

    [Theory]
    [InlineData("archidekt")]
    [InlineData("Archidekt")]
    public async Task CrawlAsync_ArchidektPlatform_RoutesToArchidektClientsWithZeroMoxfieldCalls(string platform)
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now, platform);
        var ownerClient = new CountingOwnerClient { ResolvedUsername = "snail", DeckSummaries = [new ArchidektDeckSummary { Id = "deck-1", Name = "Deck", Size = 2 }] };
        var importer = new CountingDeckImporter();
        importer.Decks["deck-1"] = [MainboardEntry("Sol Ring"), CommanderEntry("Atraxa")];
        var moxfieldOwnerClient = new CountingMoxfieldOwnerClient();
        var moxfieldImporter = new CountingMoxfieldDeckImporter();

        var samples = await CreateCrawler(harness, ownerClient, importer, now, moxfieldOwnerClient, moxfieldImporter).CrawlAsync("snail");

        Assert.Single(samples);
        Assert.Equal(1, ownerClient.ResolveUsernameCalls);
        Assert.Equal(1, ownerClient.ListDeckSummariesCalls);
        Assert.Equal(1, importer.ImportCalls);
        Assert.Equal(0, moxfieldOwnerClient.ListCalls);
        Assert.Empty(moxfieldImporter.ImportedDeckIds);
    }

    /// <summary>Verifies that the unsupported-platform warning sanitizes the creator slug.</summary>
    [Fact]
    public async Task CrawlAsync_UnsupportedPlatformWithControlCharactersInSlug_LogsSanitizedSlug()
    {
        const string slug = "sn\r\n\u001Bail";
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await CreateHarnessAsync();
        await harness.ProfileStore.UpsertAsync(new CreatorProfileSource
        {
            Slug = slug,
            Platform = "deckstats",
            ProfileUsername = "snail",
            UpdatedUtc = now
        });
        var logger = new CapturingLogger<CreatorProfileDeckCrawler>();
        var crawler = CreateCrawler(harness, new CountingOwnerClient(), new CountingDeckImporter(), now, logger: logger);

        Assert.Empty(await crawler.CrawlAsync(slug));

        Assert.Contains(logger.Entries, entry => HasState(entry, "Platform", "deckstats") && HasState(entry, "CreatorSlug", "snail"));
        Assert.DoesNotContain(logger.Entries, entry => HasState(entry, "CreatorSlug", slug));
    }

    /// <summary>Verifies that the crawler sanitizes the log and forwards the original username to the client.</summary>
    [Fact]
    public async Task CrawlAsync_UsernameContainsLineBreak_SanitizesLogAndPreservesClientInput()
    {
        const string username = "snail\r\nuser";
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await CreateHarnessAsync();
        await harness.ProfileStore.UpsertAsync(new CreatorProfileSource
        {
            Slug = "snail",
            Platform = "moxfield",
            ProfileUsername = username,
            LastCrawledUtc = now,
            UpdatedUtc = now
        });
        var logger = new CapturingLogger<CreatorProfileDeckCrawler>();
        var moxfieldOwnerClient = new CountingMoxfieldOwnerClient();
        var crawler = CreateCrawler(harness, new CountingOwnerClient(), new CountingDeckImporter(), now,
            moxfieldOwnerClient, new CountingMoxfieldDeckImporter(), logger: logger);

        await crawler.CrawlAsync("snail");

        Assert.Contains(logger.Entries, entry => HasState(entry, "AccountUsername", "snailuser"));
        Assert.DoesNotContain(logger.Entries, entry => HasState(entry, "AccountUsername", username));

        await crawler.CrawlAsync("snail", forceRefresh: true);

        Assert.Equal(1, moxfieldOwnerClient.ListCalls);
        Assert.Equal(username, moxfieldOwnerClient.LastListUsername);
    }

    [Fact]
    public async Task CrawlAsync_UnsupportedPlatform_LogsWarningAndReturnsEmptyWithoutUpstreamCalls()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now, "deckstats");
        var logger = new CapturingLogger<CreatorProfileDeckCrawler>();
        var ownerClient = new CountingOwnerClient { ResolvedUsername = "snail" };
        var importer = new CountingDeckImporter();
        var moxfieldOwnerClient = new CountingMoxfieldOwnerClient();
        var moxfieldImporter = new CountingMoxfieldDeckImporter();

        var samples = await CreateCrawler(harness, ownerClient, importer, now, moxfieldOwnerClient, moxfieldImporter, logger: logger).CrawlAsync("snail");

        Assert.Empty(samples);
        Assert.Equal(0, ownerClient.ResolveUsernameCalls + ownerClient.ListDeckSummariesCalls + importer.ImportCalls + moxfieldOwnerClient.ListCalls + moxfieldImporter.ImportedDeckIds.Count);
        Assert.Null((await harness.ProfileStore.GetBySlugAsync("snail"))!.LastCrawledUtc);
        Assert.Contains(logger.Entries, entry => HasState(entry, "Platform", "deckstats") && HasState(entry, "CreatorSlug", "snail"));
    }

    [Fact]
    public async Task CrawlAsync_UnsupportedPlatformWithFreshCrawlStamp_WarnsAndReturnsEmptyWithoutServingCache()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now, "deckstats", now.AddMinutes(-5));
        await SeedCacheAsync(harness, "mox-timeout", now);
        await SeedCacheAsync(harness, "stale", now);
        var logger = new CapturingLogger<CreatorProfileDeckCrawler>();
        var ownerClient = new CountingOwnerClient { ResolvedUsername = "snail" };
        var importer = new CountingDeckImporter();
        var moxfieldOwnerClient = new CountingMoxfieldOwnerClient();
        var moxfieldImporter = new CountingMoxfieldDeckImporter();

        var samples = await CreateCrawler(harness, ownerClient, importer, now, moxfieldOwnerClient, moxfieldImporter, logger: logger).CrawlAsync("snail");

        Assert.Empty(samples);
        Assert.Equal(0, ownerClient.ResolveUsernameCalls + ownerClient.ListDeckSummariesCalls + importer.ImportCalls + moxfieldOwnerClient.ListCalls + moxfieldImporter.ImportedDeckIds.Count);
        Assert.Equal(now.AddMinutes(-5), (await harness.ProfileStore.GetBySlugAsync("snail"))!.LastCrawledUtc);
        Assert.Contains(logger.Entries, entry => HasState(entry, "Platform", "deckstats") && HasState(entry, "CreatorSlug", "snail"));
    }

    [Fact]
    public async Task CrawlAsync_MoxfieldWarmCacheWithinWindow_ServesCacheWithZeroUpstreamCalls()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now, "moxfield", now.AddMinutes(-5));
        await SeedCacheAsync(harness, "mox-1", now);
        var ownerClient = new CountingOwnerClient { ResolvedUsername = "snail" };
        var importer = new CountingDeckImporter();
        var moxfieldOwnerClient = new CountingMoxfieldOwnerClient();
        var moxfieldImporter = new CountingMoxfieldDeckImporter();

        var samples = await CreateCrawler(harness, ownerClient, importer, now, moxfieldOwnerClient, moxfieldImporter).CrawlAsync("snail");

        Assert.Equal("mox-1", Assert.Single(samples).DeckId);
        Assert.Equal(0, ownerClient.ResolveUsernameCalls + ownerClient.ListDeckSummariesCalls + importer.ImportCalls + moxfieldOwnerClient.ListCalls + moxfieldImporter.ImportedDeckIds.Count);
        Assert.Equal(now.AddMinutes(-5), (await harness.ProfileStore.GetBySlugAsync("snail"))!.LastCrawledUtc);
    }

    [Fact]
    public async Task CrawlAsync_MoxfieldListingFails_ServesCacheAndDoesNotRestampFreshness()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now, "moxfield");
        await SeedCacheAsync(harness, "cached-1", now);
        var moxfieldOwnerClient = new CountingMoxfieldOwnerClient { Result = new MoxfieldDeckListResult { Decks = [], HasUpstreamFailure = true } };
        var ownerClient = new CountingOwnerClient { ResolvedUsername = "snail" };
        var importer = new CountingDeckImporter();
        var moxfieldImporter = new CountingMoxfieldDeckImporter();

        var samples = await CreateCrawler(harness, ownerClient, importer, now, moxfieldOwnerClient, moxfieldImporter).CrawlAsync("snail");

        Assert.Equal("cached-1", Assert.Single(samples).DeckId);
        Assert.Empty(moxfieldImporter.ImportedDeckIds);
        Assert.Equal(0, ownerClient.ResolveUsernameCalls + ownerClient.ListDeckSummariesCalls + importer.ImportCalls);
        Assert.Null((await harness.ProfileStore.GetBySlugAsync("snail"))!.LastCrawledUtc);
    }

    [Fact]
    public async Task CrawlAsync_MoxfieldListingInvalidShape_ServesCacheAndDoesNotRestampFreshness()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now, "moxfield", now.AddDays(-2));
        await SeedCacheAsync(harness, "cached-1", now);
        var handler = new StubTimestampingListingHandler("{\"totalPages\":1}");
        var pacer = new MoxfieldRequestPacer(TimeSpan.Zero);
        var moxfieldOwnerClient = CreateMoxfieldOwnerClient(handler, pacer);
        var ownerClient = new CountingOwnerClient { ResolvedUsername = "snail" };
        var importer = new CountingDeckImporter();
        var moxfieldImporter = new CountingMoxfieldDeckImporter();

        var samples = await CreateCrawler(harness, ownerClient, importer, now, moxfieldOwnerClient, moxfieldImporter, pacer).CrawlAsync("snail");

        Assert.Equal("cached-1", Assert.Single(samples).DeckId);
        Assert.Equal(1, handler.CallCount);
        Assert.Empty(moxfieldImporter.ImportedDeckIds);
        Assert.Equal(0, ownerClient.ResolveUsernameCalls + ownerClient.ListDeckSummariesCalls + importer.ImportCalls);
        Assert.Equal(now.AddDays(-2), (await harness.ProfileStore.GetBySlugAsync("snail"))!.LastCrawledUtc);
    }

    [Fact]
    public async Task CrawlAsync_MoxfieldCachedDeck_ReusesCacheWithoutImport()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now, "moxfield");
        await SeedCacheAsync(harness, "mox-1", now);
        var moxfieldOwnerClient = new CountingMoxfieldOwnerClient { Decks = [MoxfieldSummary("mox-1")] };
        var moxfieldImporter = new CountingMoxfieldDeckImporter();
        var ownerClient = new CountingOwnerClient();
        var importer = new CountingDeckImporter();

        var samples = await CreateCrawler(harness, ownerClient, importer, now, moxfieldOwnerClient, moxfieldImporter).CrawlAsync("snail");

        Assert.Equal("mox-1", Assert.Single(samples).DeckId);
        Assert.Equal(1, moxfieldOwnerClient.ListCalls);
        Assert.Empty(moxfieldImporter.ImportedDeckIds);
        Assert.Equal(0, ownerClient.ResolveUsernameCalls + ownerClient.ListDeckSummariesCalls + importer.ImportCalls);
    }

    [Fact]
    public async Task CrawlAsync_MoxfieldImportTimeout_ServesCacheAndDoesNotRestampFreshness()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        var lastCrawledUtc = now.AddDays(-2);
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now, "moxfield", lastCrawledUtc);
        await SeedCacheAsync(harness, "mox-timeout", now);
        await SeedCacheAsync(harness, "stale", now);
        var moxfieldOwnerClient = new CountingMoxfieldOwnerClient { Decks = [MoxfieldSummary("mox-timeout")] };
        var samples = await CreateCrawler(
                harness,
                new CountingOwnerClient(),
                new CountingDeckImporter(),
                now,
                moxfieldOwnerClient,
                new NeverCompletingMoxfieldDeckImporter(),
                moxfieldImportTimeout: TimeSpan.FromMilliseconds(20))
            .CrawlAsync("snail", forceRefresh: true)
            .WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal("mox-timeout", Assert.Single(samples).DeckId);
        Assert.Equal(2, (await harness.CacheStore.GetByCreatorAsync("snail")).Count);
        Assert.Equal(lastCrawledUtc, (await harness.ProfileStore.GetBySlugAsync("snail"))!.LastCrawledUtc);
    }

    [Fact]
    public async Task CrawlAsync_MoxfieldSpellbookFallback_ServesFilteredCacheAndDoesNotRestampFreshness()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        var lastCrawledUtc = now.AddDays(-2);
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now, "moxfield", lastCrawledUtc);
        await SeedCacheAsync(harness, "mox-fallback", now);
        await SeedCacheAsync(harness, "stale", now);
        var moxfieldImporter = new CountingMoxfieldDeckImporter();
        moxfieldImporter.Decks["mox-fallback"] = [MainboardEntry("Sol Ring")];
        moxfieldImporter.FallbackDeckIds.Add("mox-fallback");
        var samples = await CreateCrawler(
                harness,
                new CountingOwnerClient(),
                new CountingDeckImporter(),
                now,
                new CountingMoxfieldOwnerClient { Decks = [MoxfieldSummary("mox-fallback")] },
                moxfieldImporter)
            .CrawlAsync("snail", forceRefresh: true);

        Assert.Equal("mox-fallback", Assert.Single(samples).DeckId);
        Assert.Equal(2, (await harness.CacheStore.GetByCreatorAsync("snail")).Count);
        Assert.Equal(lastCrawledUtc, (await harness.ProfileStore.GetBySlugAsync("snail"))!.LastCrawledUtc);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CrawlAsync_MoxfieldImportTimeoutAfterPreSkippedDeck_DoesNotServeOversizedCacheRow(bool isTruncated)
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        var lastCrawledUtc = now.AddDays(-2);
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now, "moxfield", lastCrawledUtc);
        await SeedCacheAsync(harness, "mox-big", now);
        await SeedCacheAsync(harness, "mox-timeout", now);
        await SeedCacheAsync(harness, "stale", now);
        var ownerClient = new CountingMoxfieldOwnerClient
        {
            Result = new MoxfieldDeckListResult
            {
                Decks = [MoxfieldSummary("mox-big") with { MainboardCount = 106 }, MoxfieldSummary("mox-timeout")],
                HasUpstreamFailure = false,
                IsTruncated = isTruncated
            }
        };

        var crawler = CreateCrawler(
            harness,
            new CountingOwnerClient(),
            new CountingDeckImporter(),
            now,
            ownerClient,
            new NeverCompletingMoxfieldDeckImporter(),
            moxfieldImportTimeout: TimeSpan.FromMilliseconds(20));
        var samples = await crawler.CrawlAsync("snail", forceRefresh: true)
            .WaitAsync(TimeSpan.FromSeconds(5));

        Assert.DoesNotContain(samples, sample => sample.DeckId == "mox-big");
        Assert.Equal(isTruncated ? new[] { "mox-timeout", "stale" } : new[] { "mox-timeout" },
            samples.Select(sample => sample.DeckId).OrderBy(deckId => deckId, StringComparer.Ordinal).ToArray());
        Assert.Equal(lastCrawledUtc, (await harness.ProfileStore.GetBySlugAsync("snail"))!.LastCrawledUtc);
        Assert.Equal(3, (await harness.CacheStore.GetByCreatorAsync("snail")).Count);
        var skip = Assert.Single(await harness.CacheStore.GetSkippedAsync("snail"));
        Assert.Equal("mox-big", skip.DeckId);
        Assert.Equal("moxfield", skip.Platform);
        Assert.Equal("snail", skip.AccountUsername);
        Assert.Equal(106, skip.CardCount);
        var cachedSamples = await crawler.ServeCachedAsync("snail");
        // Why: Task 3 uses the persisted platform and deck ID to veto the retained cache sample.
        var oversized = Assert.Single(cachedSamples, sample => sample.DeckId == skip.DeckId);
        Assert.Equal(skip.Platform, oversized.Platform);
    }

    [Fact]
    public async Task CrawlAsync_MoxfieldHttpCancellationAfterImportTimeout_ServesFilteredCacheWithoutRestamp()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        var lastCrawledUtc = now.AddDays(-2);
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now, "moxfield", lastCrawledUtc);
        await SeedCacheAsync(harness, "mox-timeout", now);
        await SeedCacheAsync(harness, "stale", now);
        var ownerClient = new CountingMoxfieldOwnerClient { Decks = [MoxfieldSummary("mox-timeout")] };

        var samples = await CreateCrawler(
                harness,
                new CountingOwnerClient(),
                new CountingDeckImporter(),
                now,
                ownerClient,
                new HttpCancellationMoxfieldDeckImporter(),
                moxfieldImportTimeout: TimeSpan.FromMilliseconds(20))
            .CrawlAsync("snail", forceRefresh: true)
            .WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal("mox-timeout", Assert.Single(samples).DeckId);
        Assert.Equal(2, (await harness.CacheStore.GetByCreatorAsync("snail")).Count);
        Assert.Equal(lastCrawledUtc, (await harness.ProfileStore.GetBySlugAsync("snail"))!.LastCrawledUtc);
    }

    [Fact]
    public async Task CrawlAsync_ArchidektDeckWithMaybeboardAndSideboard_CachesOnlyCommanderAndMainboard()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now);
        var ownerClient = new CountingOwnerClient { DeckSummaries = [new ArchidektDeckSummary { Id = "deck-1", Name = "Deck", Size = 100 }] };
        var importer = new CountingDeckImporter();
        importer.Decks["deck-1"] =
        [
            new DeckEntry { Name = "Rat Colony", NormalizedName = "rat colony", Quantity = 99, Board = "mainboard" },
            CommanderEntry("Atraxa"),
            new DeckEntry { Name = "Island", NormalizedName = "island", Quantity = 10, Board = "maybeboard" },
            new DeckEntry { Name = "Swamp", NormalizedName = "swamp", Quantity = 2, Board = "sideboard" }
        ];

        var samples = await CreateCrawler(harness, ownerClient, importer, now)
            .CrawlAsync("snail", forceRefresh: true);

        var sample = Assert.Single(samples);
        Assert.Equal(100, sample.CardCount);
        Assert.Single(StapleStripper.FilterOversized(samples));
        Assert.All(sample.Entries, entry => Assert.Contains(entry.Board, new[] { "commander", "mainboard" }));
        Assert.Equal(sample.CardCount, sample.Entries.Sum(entry => entry.Quantity));
        var cached = Assert.Single(await harness.CacheStore.GetByCreatorAsync("snail"));
        Assert.Equal(sample.CardCount, cached.Size);
        Assert.All(cached.Entries, entry => Assert.Contains(entry.Board, new[] { "commander", "mainboard" }));
    }

    [Fact]
    public async Task CrawlAsync_ArchidektMaybeboardOnlyChange_ReusesCachedRowOnForceRefresh()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now);
        var ownerClient = new CountingOwnerClient { DeckSummaries = [new ArchidektDeckSummary { Id = "deck-1", Name = "Deck", Size = 100 }] };
        var importer = new CountingDeckImporter();
        var mainboard = new DeckEntry { Name = "Rat Colony", NormalizedName = "rat colony", Quantity = 60, Board = "mainboard" };
        importer.Decks["deck-1"] =
        [
            mainboard, CommanderEntry("Atraxa"),
            new DeckEntry { Name = "Island", NormalizedName = "island", Quantity = 2, Board = "maybeboard" }
        ];
        await CreateCrawler(harness, ownerClient, importer, now)
            .CrawlAsync("snail", forceRefresh: true);
        importer.Decks["deck-1"] =
        [
            mainboard, CommanderEntry("Atraxa"),
            new DeckEntry { Name = "Swamp", NormalizedName = "swamp", Quantity = 2, Board = "maybeboard" },
            new DeckEntry { Name = "Forest", NormalizedName = "forest", Quantity = 1, Board = "sideboard" }
        ];
        await CreateCrawler(harness, ownerClient, importer, now.AddHours(1))
            .CrawlAsync("snail", forceRefresh: true);

        var cached = Assert.Single(await harness.CacheStore.GetByCreatorAsync("snail"));
        Assert.Equal(2, importer.ImportedDeckIds.Count);
        Assert.Equal(now, cached.CachedUtc);
        Assert.All(cached.Entries, entry => Assert.Contains(entry.Board, new[] { "commander", "mainboard" }));
    }

    [Fact]
    public async Task CrawlAsync_ArchidektOversizedDeck_IsSkippedAndNotCached()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now);
        var ownerClient = new CountingOwnerClient
        {
            DeckSummaries = [new ArchidektDeckSummary { Id = "deck-big", Name = "Deck", Size = 100 }]
        };
        var importer = new CountingDeckImporter();
        importer.Decks["deck-big"] =
        [
            new DeckEntry { Name = "Rat Colony", NormalizedName = "rat colony", Quantity = 105, Board = "mainboard" },
            CommanderEntry("Atraxa")
        ];

        var samples = await CreateCrawler(harness, ownerClient, importer, now)
            .CrawlAsync("snail", forceRefresh: true);

        Assert.Empty(samples);
        Assert.Single(importer.ImportedDeckIds);
        Assert.Empty(await harness.CacheStore.GetByCreatorAsync("snail"));
    }

    [Theory]
    [InlineData(99)]
    [InlineData(104)]
    public async Task CrawlAsync_MoxfieldDeckWithMaybeboardAndSideboard_CachesOnlyCommanderAndMainboard(int mainboardQuantity)
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now, "moxfield");
        var ownerClient = new CountingMoxfieldOwnerClient { Decks = [MoxfieldSummary("mox-1")] };
        var importer = new CountingMoxfieldDeckImporter();
        importer.Decks["mox-1"] =
        [
            new DeckEntry { Name = "Rat Colony", NormalizedName = "rat colony", Quantity = mainboardQuantity, Board = "mainboard" },
            CommanderEntry("Atraxa"),
            new DeckEntry { Name = "Island", NormalizedName = "island", Quantity = 10, Board = "maybeboard" },
            new DeckEntry { Name = "Swamp", NormalizedName = "swamp", Quantity = 2, Board = "sideboard" }
        ];

        var samples = await CreateCrawler(harness, new CountingOwnerClient(), new CountingDeckImporter(), now, ownerClient, importer)
            .CrawlAsync("snail", forceRefresh: true);

        var sample = Assert.Single(samples);
        Assert.Equal(mainboardQuantity + 1, sample.CardCount);
        Assert.All(sample.Entries, entry => Assert.Contains(entry.Board, new[] { "commander", "mainboard" }));
        Assert.Equal(sample.CardCount, sample.Entries.Sum(entry => entry.Quantity));
        var cached = Assert.Single(await harness.CacheStore.GetByCreatorAsync("snail"));
        Assert.Equal(sample.CardCount, cached.Size);
        Assert.All(cached.Entries, entry => Assert.Contains(entry.Board, new[] { "commander", "mainboard" }));
    }

    [Fact]
    public async Task CrawlAsync_MoxfieldMaybeboardOnlyChange_ReusesCachedRowOnForceRefresh()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now, "moxfield");
        var ownerClient = new CountingMoxfieldOwnerClient { Decks = [MoxfieldSummary("mox-1")] };
        var importer = new CountingMoxfieldDeckImporter();
        var mainboard = new DeckEntry { Name = "Rat Colony", NormalizedName = "rat colony", Quantity = 60, Board = "mainboard" };
        importer.Decks["mox-1"] =
        [
            mainboard, CommanderEntry("Atraxa"),
            new DeckEntry { Name = "Island", NormalizedName = "island", Quantity = 2, Board = "maybeboard" }
        ];
        await CreateCrawler(harness, new CountingOwnerClient(), new CountingDeckImporter(), now, ownerClient, importer)
            .CrawlAsync("snail", forceRefresh: true);
        importer.Decks["mox-1"] =
        [
            mainboard, CommanderEntry("Atraxa"),
            new DeckEntry { Name = "Swamp", NormalizedName = "swamp", Quantity = 2, Board = "maybeboard" },
            new DeckEntry { Name = "Forest", NormalizedName = "forest", Quantity = 1, Board = "sideboard" }
        ];
        await CreateCrawler(harness, new CountingOwnerClient(), new CountingDeckImporter(), now.AddHours(1), ownerClient, importer)
            .CrawlAsync("snail", forceRefresh: true);

        var cached = Assert.Single(await harness.CacheStore.GetByCreatorAsync("snail"));
        Assert.Equal(2, importer.ImportedDeckIds.Count);
        Assert.Equal(now, cached.CachedUtc);
        Assert.All(cached.Entries, entry => Assert.Contains(entry.Board, new[] { "commander", "mainboard" }));
    }

    [Fact]
    public async Task CrawlAsync_MoxfieldOversizedDeck_IsSkippedAndNotCached()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now, "moxfield");
        await SeedCacheAsync(harness, "mox-big", now);
        var moxfieldOwnerClient = new CountingMoxfieldOwnerClient { Decks = [MoxfieldSummary("mox-big"), MoxfieldSummary("mox-1")] };
        var moxfieldImporter = new CountingMoxfieldDeckImporter();
        moxfieldImporter.Decks["mox-big"] = [new DeckEntry { Name = "Rat Colony", NormalizedName = "rat colony", Quantity = 105, Board = "mainboard" }, CommanderEntry("Atraxa"), new DeckEntry { Name = "Island", NormalizedName = "island", Quantity = 5, Board = "maybeboard" }];
        moxfieldImporter.Decks["mox-1"] = [MainboardEntry("Sol Ring"), CommanderEntry("Atraxa"), new DeckEntry { Name = "Island", NormalizedName = "island", Quantity = 1, Board = "maybeboard" }];
        var ownerClient = new CountingOwnerClient();
        var importer = new CountingDeckImporter();

        var samples = await CreateCrawler(harness, ownerClient, importer, now, moxfieldOwnerClient, moxfieldImporter).CrawlAsync("snail", forceRefresh: true);

        Assert.Equal(1, moxfieldOwnerClient.ListCalls);
        Assert.Equal(["mox-big", "mox-1"], moxfieldImporter.ImportedDeckIds);
        Assert.Equal(0, ownerClient.ResolveUsernameCalls + ownerClient.ListDeckSummariesCalls + importer.ImportCalls);
        Assert.Equal("mox-1", Assert.Single(samples).DeckId);
        var cacheEntries = await harness.CacheStore.GetByCreatorAsync("snail");
        Assert.DoesNotContain(cacheEntries, entry => entry.DeckId == "mox-big");
        Assert.Contains(cacheEntries, entry => entry.DeckId == "mox-1");
        Assert.DoesNotContain(cacheEntries.Single(entry => entry.DeckId == "mox-1").Entries, entry => entry.Board == "maybeboard");
        Assert.Equal(now, (await harness.ProfileStore.GetBySlugAsync("snail"))!.LastCrawledUtc);
    }

    [Fact]
    public async Task CrawlAsync_MoxfieldCompleteListing_PrunesUnlistedCacheRows()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now, "moxfield");
        await SeedCacheAsync(harness, "mox-1", now);
        await SeedCacheAsync(harness, "stale", now);
        var ownerClient = new CountingOwnerClient();
        var importer = new CountingDeckImporter();
        var moxfieldOwnerClient = new CountingMoxfieldOwnerClient { Decks = [MoxfieldSummary("mox-1")] };
        var moxfieldImporter = new CountingMoxfieldDeckImporter();

        var samples = await CreateCrawler(harness, ownerClient, importer, now, moxfieldOwnerClient, moxfieldImporter).CrawlAsync("snail");

        Assert.Equal(["mox-1"], samples.Select(sample => sample.DeckId));
        Assert.Equal(["mox-1"], (await harness.CacheStore.GetByCreatorAsync("snail")).Select(entry => entry.DeckId));
    }

    [Fact]
    public async Task CrawlAsync_MoxfieldTruncatedListing_DoesNotPruneUnlistedCacheRows()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now, "moxfield");
        await SeedCacheAsync(harness, "mox-1", now);
        await SeedCacheAsync(harness, "stale", now);
        var moxfieldOwnerClient = new CountingMoxfieldOwnerClient
        {
            Result = new MoxfieldDeckListResult { Decks = [MoxfieldSummary("mox-1")], HasUpstreamFailure = false, IsTruncated = true },
        };

        var samples = await CreateCrawler(harness, new CountingOwnerClient(), new CountingDeckImporter(), now, moxfieldOwnerClient, new CountingMoxfieldDeckImporter())
            .CrawlAsync("snail");

        Assert.Equal(["mox-1"], samples.Select(sample => sample.DeckId));
        Assert.Equal(["mox-1", "stale"], (await harness.CacheStore.GetByCreatorAsync("snail")).Select(entry => entry.DeckId).Order());
    }

    [Fact]
    public async Task CrawlAsync_MoxfieldDeckFetchBlocked_StopsCrawlServesCacheAndDoesNotRestampFreshness()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now, "moxfield");
        await SeedCacheAsync(harness, "old-1", now);
        var moxfieldOwnerClient = new CountingMoxfieldOwnerClient { Decks = [MoxfieldSummary("mox-1"), MoxfieldSummary("mox-2"), MoxfieldSummary("mox-3")] };
        var moxfieldImporter = new CountingMoxfieldDeckImporter { FallbackDeckIds = ["mox-2"] };
        moxfieldImporter.Decks["mox-1"] = [MainboardEntry("Sol Ring")];
        moxfieldImporter.Decks["mox-2"] = [MainboardEntry("Arcane Signet")];
        moxfieldImporter.Decks["mox-3"] = [MainboardEntry("Mana Crypt")];
        var ownerClient = new CountingOwnerClient();
        var importer = new CountingDeckImporter();

        var samples = await CreateCrawler(harness, ownerClient, importer, now, moxfieldOwnerClient, moxfieldImporter).CrawlAsync("snail");

        Assert.Equal(["mox-1", "mox-2"], moxfieldImporter.ImportedDeckIds);
        Assert.Equal(["mox-1"], samples.Select(sample => sample.DeckId));
        var cacheEntries = await harness.CacheStore.GetByCreatorAsync("snail");
        Assert.Contains(cacheEntries, entry => entry.DeckId == "mox-1");
        Assert.Contains(cacheEntries, entry => entry.DeckId == "old-1");
        Assert.DoesNotContain(cacheEntries, entry => entry.DeckId is "mox-2" or "mox-3");
        Assert.Equal(0, ownerClient.ResolveUsernameCalls + ownerClient.ListDeckSummariesCalls + importer.ImportCalls);
        Assert.Null((await harness.ProfileStore.GetBySlugAsync("snail"))!.LastCrawledUtc);
    }

    [Fact]
    public async Task CrawlAsync_MoxfieldImports_ArePacedThroughSharedPacer()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now, "moxfield");
        var moxfieldOwnerClient = new CountingMoxfieldOwnerClient { Decks = [MoxfieldSummary("mox-1"), MoxfieldSummary("mox-2")] };
        var moxfieldImporter = new CountingMoxfieldDeckImporter();
        moxfieldImporter.Decks["mox-1"] = [MainboardEntry("Sol Ring")];
        moxfieldImporter.Decks["mox-2"] = [MainboardEntry("Mana Crypt")];
        var ownerClient = new CountingOwnerClient();
        var importer = new CountingDeckImporter();

        await CreateCrawler(harness, ownerClient, importer, now, moxfieldOwnerClient, moxfieldImporter, new MoxfieldRequestPacer(TimeSpan.FromMilliseconds(150))).CrawlAsync("snail");

        Assert.Equal(2, moxfieldImporter.ImportTimestamps.Count);
        Assert.True(moxfieldImporter.ImportTimestamps[1] - moxfieldImporter.ImportTimestamps[0] >= TimeSpan.FromMilliseconds(120));
        Assert.Equal(0, ownerClient.ResolveUsernameCalls + ownerClient.ListDeckSummariesCalls + importer.ImportCalls);
    }

    [Fact]
    public async Task CrawlAsync_MoxfieldListingThenImport_SharesOnePacerAcrossClientAndCrawler()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now, "moxfield");
        var pacer = new MoxfieldRequestPacer(TimeSpan.FromMilliseconds(150));
        var handler = new StubTimestampingListingHandler("{\"totalPages\":1,\"data\":[{\"publicId\":\"mox-1\",\"name\":\"Deck\",\"format\":\"commander\",\"visibility\":\"public\"}]}");
        var moxfieldImporter = new CountingMoxfieldDeckImporter();
        moxfieldImporter.Decks["mox-1"] = [MainboardEntry("Sol Ring")];
        var ownerClient = new CountingOwnerClient();
        var importer = new CountingDeckImporter();

        await CreateCrawler(harness, ownerClient, importer, now, CreateMoxfieldOwnerClient(handler, pacer), moxfieldImporter, pacer)
            .CrawlAsync("snail")
            .WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Single(moxfieldImporter.ImportTimestamps);
        Assert.True(moxfieldImporter.ImportTimestamps[0] - handler.ResponseTimestamps.Single() >= TimeSpan.FromMilliseconds(120));
        Assert.Equal(0, ownerClient.ResolveUsernameCalls + ownerClient.ListDeckSummariesCalls + importer.ImportCalls);
    }

    [Fact]
    public async Task CrawlAsync_MoxfieldListingMainboardCountOverCap_SkipsBeforeImportAndCache()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now, "moxfield");
        await SeedCacheAsync(harness, "mox-big-cached", now);
        var pacer = new MoxfieldRequestPacer(TimeSpan.Zero);
        var handler = new StubTimestampingListingHandler("""
            {"totalPages":1,"data":[
              {"publicId":"mox-big","name":"Big","format":"commander","mainboardCount":120},
              {"publicId":"mox-big-cached","name":"Cached big","format":"commander","mainboardCount":106},
              {"publicId":"mox-edge","name":"Edge","format":"commander","mainboardCount":105},
              {"publicId":"mox-1","name":"Unknown count","format":"commander"}
            ]}
            """);
        var moxfieldImporter = new CountingMoxfieldDeckImporter();
        foreach (var deckId in new[] { "mox-big", "mox-big-cached", "mox-edge", "mox-1" })
        {
            moxfieldImporter.Decks[deckId] = [MainboardEntry("Sol Ring")];
        }

        var samples = await CreateCrawler(harness, new CountingOwnerClient(), new CountingDeckImporter(), now,
            CreateMoxfieldOwnerClient(handler, pacer), moxfieldImporter, pacer).CrawlAsync("snail");

        Assert.Equal(["mox-edge", "mox-1"], moxfieldImporter.ImportedDeckIds);
        Assert.Equal(["mox-edge", "mox-1"], samples.Select(sample => sample.DeckId));
        var cache = await harness.CacheStore.GetByCreatorAsync("snail");
        Assert.DoesNotContain(cache, entry => entry.DeckId == "mox-big");
        Assert.DoesNotContain(cache, entry => entry.DeckId == "mox-big-cached");
        var refreshed = await harness.ProfileStore.GetBySlugAsync("snail");
        Assert.Equal(now, refreshed?.LastCrawledUtc);
    }

    /// <summary>Verifies that mixed-platform crawls measure both accounts and stamp each success.</summary>
    [Fact]
    public async Task CrawlAsync_TwoAccountsDifferentPlatforms_ReturnsUnionAndStampsEach()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now);
        await AddCrawlAccountAsync(harness, "moxfield", "other", now);
        var moxfield = new CountingMoxfieldOwnerClient { Decks = [MoxfieldSummary("m1")] };
        var moxfieldImporter = new CountingMoxfieldDeckImporter();
        moxfieldImporter.Decks["m1"] = [MainboardEntry("Arcane Signet")];
        var archidektImporter = new CountingDeckImporter();
        archidektImporter.Decks["100"] = [MainboardEntry("Sol Ring")];
        var sut = CreateCrawler(harness, ArchidektListing("100"), archidektImporter, now, moxfield, moxfieldImporter);

        var samples = await sut.CrawlAsync("snail");

        Assert.Equal(new[] { "100", "m1" }, samples.Select(sample => sample.DeckId).Order(StringComparer.Ordinal));
        Assert.Equal("other", moxfield.LastListUsername);
        Assert.Equal(2, (await harness.CacheStore.GetMembershipsAsync("snail")).Count);
        var accounts = await harness.ProfileStore.ListAccountsAsync("snail");
        Assert.Equal(2, accounts.Count);
        Assert.All(accounts, account => Assert.Equal(now, account.LastCrawledUtc));
        Assert.Equal(now, (await harness.ProfileStore.GetBySlugAsync("snail"))!.LastCrawledUtc);
    }

    /// <summary>Verifies that pruning respects both platform and account identity.</summary>
    [Fact]
    public async Task CrawlAsync_TwoMoxfieldAccounts_CompleteListing_PrunesOnlyThatAccount()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now, platform: "moxfield");
        await AddCrawlAccountAsync(harness, "moxfield", "b", now);
        await AddCrawlAccountAsync(harness, "archidekt", "snail", now, lastCrawledUtc: now);
        await SeedOwnedCacheAsync(harness, "moxfield", "snail", "m1", now);
        await SeedOwnedCacheAsync(harness, "moxfield", "snail", "m2", now);
        await SeedOwnedCacheAsync(harness, "moxfield", "b", "m3", now);
        await SeedOwnedCacheAsync(harness, "archidekt", "snail", "100", now);
        var owner = new AccountMoxfieldOwnerClient(username => MoxfieldListing(username == "snail" ? "m1" : "m3"));
        var sut = CreateCrawler(harness, new CountingOwnerClient(), new CountingDeckImporter(), now, owner);

        var samples = await sut.CrawlAsync("snail");

        var expected = new[] { "100", "m1", "m3" };
        Assert.Equal(expected, samples.Select(sample => sample.DeckId).Order(StringComparer.Ordinal));
        Assert.Equal(expected, (await harness.CacheStore.GetByCreatorAsync("snail")).Select(entry => entry.DeckId).Order(StringComparer.Ordinal));
        Assert.Equal(new[] { "snail", "b" }, owner.ListedUsernames);
    }

    /// <summary>Verifies that co-authors retain their memberships and share one measured sample.</summary>
    [Fact]
    public async Task CrawlAsync_DeckListedByTwoAccounts_KeptAndMeasuredOnce()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now, platform: "moxfield");
        await AddCrawlAccountAsync(harness, "moxfield", "b", now);
        var owner = new CountingMoxfieldOwnerClient { Decks = [MoxfieldSummary("m5")] };
        var importer = new CountingMoxfieldDeckImporter();
        importer.Decks["m5"] = [MainboardEntry("Sol Ring")];

        Assert.Equal("m5", Assert.Single(await CreateCrawler(harness, new CountingOwnerClient(),
            new CountingDeckImporter(), now, owner, importer).CrawlAsync("snail")).DeckId);
        Assert.Equal("m5", Assert.Single(await CreateCrawler(harness, new CountingOwnerClient(),
            new CountingDeckImporter(), now.AddHours(2), owner, importer).CrawlAsync("snail")).DeckId);

        Assert.Equal(4, owner.ListCalls);
        Assert.Equal(new[] { "m5" }, importer.ImportedDeckIds);
        Assert.Equal("m5", Assert.Single(await harness.CacheStore.GetByCreatorAsync("snail")).DeckId);
        Assert.Equal(new[] { "b", "snail" }, (await harness.CacheStore.GetMembershipsAsync("snail"))
            .Select(membership => membership.AccountUsername).Order(StringComparer.Ordinal));
    }

    /// <summary>Verifies that a warm co-author preserves a shared deck during another account's prune.</summary>
    [Fact]
    public async Task CrawlAsync_StaleOwnerPrunesWhileCoAuthorWarm_SharedDeckSurvives()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now, platform: "moxfield");
        await AddCrawlAccountAsync(harness, "moxfield", "b", now, lastCrawledUtc: now);
        await SeedOwnedCacheAsync(harness, "moxfield", "snail", "m5", now);
        await harness.CacheStore.AttributeAsync("snail", "moxfield", "b", ["m5"]);
        var owner = new CountingMoxfieldOwnerClient();
        var sut = CreateCrawler(harness, new CountingOwnerClient(), new CountingDeckImporter(), now, owner);

        var samples = await sut.CrawlAsync("snail");

        Assert.Equal("m5", Assert.Single(samples).DeckId);
        Assert.Equal("m5", Assert.Single(await harness.CacheStore.GetByCreatorAsync("snail")).DeckId);
        Assert.Equal("b", Assert.Single(await harness.CacheStore.GetMembershipsAsync("snail")).AccountUsername);
        Assert.Equal(1, owner.ListCalls);
        Assert.Equal("snail", owner.LastListUsername);
    }

    /// <summary>Verifies that legacy attribution precedes secondary attribution and pruning.</summary>
    [Fact]
    public async Task CrawlAsync_LegacyRowFreshPrimarySecondaryListsSameId_RowSurvivesSecondaryPruneAndRemove()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now, "moxfield", lastCrawledUtc: now);
        await AddCrawlAccountAsync(harness, "moxfield", "b", now);
        await RemoveMaterializedPrimaryAsync(harness);
        await SeedCacheAsync(harness, "m5", now);
        var firstOwner = new CountingMoxfieldOwnerClient { Decks = [MoxfieldSummary("m5")] };

        var first = await CreateCrawler(harness, new CountingOwnerClient(), new CountingDeckImporter(), now, firstOwner)
            .CrawlAsync("snail");

        Assert.Equal("m5", Assert.Single(first).DeckId);
        Assert.Equal("b", firstOwner.LastListUsername);
        Assert.Equal(2, (await harness.CacheStore.GetMembershipsAsync("snail")).Count);

        await harness.ProfileStore.SetAccountLastCrawledAsync("snail", "moxfield", "snail", now.AddHours(2));
        var secondOwner = new CountingMoxfieldOwnerClient();
        var second = await CreateCrawler(harness, new CountingOwnerClient(), new CountingDeckImporter(), now.AddHours(2), secondOwner)
            .CrawlAsync("snail");

        Assert.Equal("m5", Assert.Single(second).DeckId);
        Assert.Equal("b", secondOwner.LastListUsername);
        Assert.Equal("snail", Assert.Single(await harness.CacheStore.GetMembershipsAsync("snail")).AccountUsername);
        await harness.ProfileStore.RemoveAccountAsync("snail", "moxfield", "b");
        Assert.Equal("m5", Assert.Single(await harness.CacheStore.GetByCreatorAsync("snail")).DeckId);
        Assert.Equal("snail", Assert.Single(await harness.CacheStore.GetMembershipsAsync("snail")).AccountUsername);
    }

    /// <summary>Verifies that a failed listing preserves the account's sole and shared cache rows.</summary>
    [Fact]
    public async Task CrawlAsync_OneAccountListingFails_KeepsItsMembershipsAndRows()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now, platform: "moxfield");
        await AddCrawlAccountAsync(harness, "moxfield", "b", now);
        await SeedOwnedCacheAsync(harness, "moxfield", "snail", "shared", now);
        await SeedOwnedCacheAsync(harness, "moxfield", "b", "failed-only", now);
        await harness.CacheStore.AttributeAsync("snail", "moxfield", "b", ["shared"]);
        var owner = new AccountMoxfieldOwnerClient(username => username == "b"
            ? new MoxfieldDeckListResult { Decks = [], HasUpstreamFailure = true }
            : MoxfieldListing());
        var sut = CreateCrawler(harness, new CountingOwnerClient(), new CountingDeckImporter(), now, owner);

        var samples = await sut.CrawlAsync("snail");

        var expected = new[] { "failed-only", "shared" };
        Assert.Equal(expected, samples.Select(sample => sample.DeckId).Order(StringComparer.Ordinal));
        Assert.Equal(expected, (await harness.CacheStore.GetByCreatorAsync("snail")).Select(entry => entry.DeckId).Order(StringComparer.Ordinal));
        var memberships = await harness.CacheStore.GetMembershipsAsync("snail");
        Assert.Equal(2, memberships.Count);
        Assert.All(memberships, membership => Assert.Equal("b", membership.AccountUsername));
        Assert.Null(Assert.Single(await harness.ProfileStore.ListAccountsAsync("snail"), account => account.Username == "b").LastCrawledUtc);
    }

    /// <summary>Verifies that only stale accounts make upstream requests and receive new stamps.</summary>
    [Fact]
    public async Task CrawlAsync_OneAccountFresh_OtherStale_CrawlsOnlyStale()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await CreateHarnessAsync();
        var warmStamp = now.AddMinutes(-5);
        await SeedSourceAsync(harness.ProfileStore, now, "moxfield", lastCrawledUtc: warmStamp);
        await AddCrawlAccountAsync(harness, "moxfield", "b", now);
        await SeedOwnedCacheAsync(harness, "moxfield", "snail", "warm", now);
        var owner = new CountingMoxfieldOwnerClient { Decks = [MoxfieldSummary("stale")] };
        var importer = new CountingMoxfieldDeckImporter();
        importer.Decks["stale"] = [MainboardEntry("Sol Ring")];
        var sut = CreateCrawler(harness, new CountingOwnerClient(), new CountingDeckImporter(), now, owner, importer);

        var samples = await sut.CrawlAsync("snail");

        Assert.Equal(new[] { "stale", "warm" }, samples.Select(sample => sample.DeckId).Order(StringComparer.Ordinal));
        Assert.Equal(1, owner.ListCalls);
        Assert.Equal("b", owner.LastListUsername);
        var accounts = await harness.ProfileStore.ListAccountsAsync("snail");
        Assert.Equal(warmStamp, Assert.Single(accounts, account => account.IsPrimary).LastCrawledUtc);
        Assert.Equal(now, Assert.Single(accounts, account => account.Username == "b").LastCrawledUtc);
    }

    /// <summary>Verifies that an upstream failure serves owned cache while other accounts still crawl.</summary>
    [Fact]
    public async Task CrawlAsync_OneAccountUpstreamFailure_ServesItsCacheAndCrawlsOther()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now);
        await AddCrawlAccountAsync(harness, "moxfield", "b", now);
        await SeedOwnedCacheAsync(harness, "archidekt", "snail", "cached", now);
        var archidekt = new CountingOwnerClient
        {
            ResolvedUsername = "snail",
            DeckListResult = new ArchidektDeckListResult { Decks = [], HasUpstreamFailure = true }
        };
        var moxfield = new CountingMoxfieldOwnerClient { Decks = [MoxfieldSummary("new")] };
        var importer = new CountingMoxfieldDeckImporter();
        importer.Decks["new"] = [MainboardEntry("Sol Ring")];
        var sut = CreateCrawler(harness, archidekt, new CountingDeckImporter(), now, moxfield, importer);

        var samples = await sut.CrawlAsync("snail");

        Assert.Equal(new[] { "cached", "new" }, samples.Select(sample => sample.DeckId).Order(StringComparer.Ordinal));
        Assert.Equal(1, archidekt.ListDeckSummariesCalls);
        Assert.Equal(new[] { "new" }, importer.ImportedDeckIds);
        var accounts = await harness.ProfileStore.ListAccountsAsync("snail");
        Assert.Null(Assert.Single(accounts, account => account.IsPrimary).LastCrawledUtc);
        Assert.Equal(now, Assert.Single(accounts, account => account.Username == "b").LastCrawledUtc);
    }

    /// <summary>Verifies that a legacy source serves its warm cache after lazy account materialization.</summary>
    [Fact]
    public async Task CrawlAsync_LegacySourceAndUnattributedRows_ServesSameDecks()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now, lastCrawledUtc: now);
        await RemoveMaterializedPrimaryAsync(harness);
        await SeedCacheAsync(harness, "01", now);
        await SeedCacheAsync(harness, "02", now);
        var owner = new CountingOwnerClient();
        var sut = CreateCrawler(harness, owner, new CountingDeckImporter(), now);

        var samples = await sut.CrawlAsync("snail");

        Assert.Equal(new[] { "01", "02" }, samples.Select(sample => sample.DeckId).Order(StringComparer.Ordinal));
        Assert.Equal(0, owner.ResolveUsernameCalls);
        Assert.Equal(now, Assert.Single(await harness.ProfileStore.ListAccountsAsync("snail")).LastCrawledUtc);
        var memberships = await harness.CacheStore.GetMembershipsAsync("snail");
        Assert.Equal(2, memberships.Count);
        Assert.All(memberships, membership => Assert.Equal("snail", membership.AccountUsername));
    }

    /// <summary>Verifies that stale legacy rows are attributed and reused across crawls without importing.</summary>
    [Fact]
    public async Task CrawlAsync_LegacyRowHashHit_StampsAttributionWithZeroImports()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now, lastCrawledUtc: now.AddHours(-2));
        await RemoveMaterializedPrimaryAsync(harness);
        await SeedCacheAsync(harness, "01", now);
        await SeedCacheAsync(harness, "02", now);
        var owner = ArchidektListing("01", "02");
        var importer = new CountingDeckImporter();
        var later = now.AddHours(2);

        var cache = new RecordingCreatorDeckCacheStore(harness.CacheStore);
        var first = await CreateCrawler(harness, owner, importer, now, cacheStore: cache).CrawlAsync("snail");

        var expected = new[] { "01", "02" };
        Assert.Equal(expected, Assert.Single(cache.AttributionBatches).Order(StringComparer.Ordinal));

        var second = await CreateCrawler(harness, owner, importer, later, cacheStore: cache).CrawlAsync("snail");

        Assert.Equal(2, cache.AttributionBatches.Count);
        Assert.Equal(expected, cache.AttributionBatches[1].Order(StringComparer.Ordinal));
        Assert.Equal(expected, first.Select(sample => sample.DeckId).Order(StringComparer.Ordinal));
        Assert.Equal(expected, second.Select(sample => sample.DeckId).Order(StringComparer.Ordinal));
        Assert.Equal(2, owner.ListDeckSummariesCalls);
        Assert.Empty(importer.ImportedDeckIds);
        var rows = await harness.CacheStore.GetByCreatorAsync("snail");
        Assert.All(rows, row => Assert.Equal("archidekt", row.Platform));
        var memberships = await harness.CacheStore.GetMembershipsAsync("snail");
        Assert.Equal(expected, memberships.Select(membership => membership.DeckId).Order(StringComparer.Ordinal));
        Assert.All(memberships, membership => Assert.Equal("snail", membership.AccountUsername));
        Assert.Equal(later, Assert.Single(await harness.ProfileStore.ListAccountsAsync("snail")).LastCrawledUtc);
    }

    /// <summary>Verifies that matching imported content gains membership without rewriting its cache row.</summary>
    [Fact]
    public async Task CrawlAsync_ForceRefreshHashEqual_AttributesWithoutUpsert()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now, platform: "moxfield");
        var importer = new CountingMoxfieldDeckImporter();
        importer.Decks["m1"] = [MainboardEntry("Sol Ring")];
        var firstOwner = new CountingMoxfieldOwnerClient { Decks = [MoxfieldSummary("m1")] };
        await CreateCrawler(harness, new CountingOwnerClient(), new CountingDeckImporter(), now, firstOwner, importer)
            .CrawlAsync("snail");
        importer.ImportedDeckIds.Clear();
        await AddCrawlAccountAsync(harness, "moxfield", "b", now);
        var owner = new AccountMoxfieldOwnerClient(username => username == "snail"
            ? new MoxfieldDeckListResult { Decks = [], HasUpstreamFailure = true }
            : MoxfieldListing("m1"));
        var sut = CreateCrawler(harness, new CountingOwnerClient(), new CountingDeckImporter(), now.AddMinutes(5), owner, importer);

        var samples = await sut.CrawlAsync("snail", forceRefresh: true);

        Assert.Equal("m1", Assert.Single(samples).DeckId);
        Assert.Equal(new[] { "m1" }, importer.ImportedDeckIds);
        Assert.Equal(now, Assert.Single(await harness.CacheStore.GetByCreatorAsync("snail")).CachedUtc);
        Assert.Equal(new[] { "b", "snail" }, (await harness.CacheStore.GetMembershipsAsync("snail"))
            .Select(membership => membership.AccountUsername).Order(StringComparer.Ordinal));
    }

    /// <summary>Verifies that a truncated listing stamps freshness and retains unlisted memberships.</summary>
    [Fact]
    public async Task CrawlAsync_MoxfieldTruncatedListing_StampsAndSkipsPrune()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now, platform: "moxfield");
        await SeedOwnedCacheAsync(harness, "moxfield", "snail", "listed", now);
        await SeedOwnedCacheAsync(harness, "moxfield", "snail", "unlisted", now);
        var owner = new CountingMoxfieldOwnerClient
        {
            Result = new MoxfieldDeckListResult { Decks = [MoxfieldSummary("listed")], IsTruncated = true, HasUpstreamFailure = false }
        };
        var sut = CreateCrawler(harness, new CountingOwnerClient(), new CountingDeckImporter(), now, owner);

        await sut.CrawlAsync("snail");

        Assert.Equal(2, (await harness.CacheStore.GetMembershipsAsync("snail")).Count);
        Assert.Contains(await harness.CacheStore.GetByCreatorAsync("snail"), entry => entry.DeckId == "unlisted");
        Assert.Equal(now, Assert.Single(await harness.ProfileStore.ListAccountsAsync("snail")).LastCrawledUtc);
        Assert.Equal(now, (await harness.ProfileStore.GetBySlugAsync("snail"))!.LastCrawledUtc);
    }

    /// <summary>Verifies that a cross-platform collision serves both samples and retries the uncached deck.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CrawlAsync_SameRawIdOnTwoPlatforms_SecondCrawlStillReturnsBoth(bool startWarm)
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now);
        await AddCrawlAccountAsync(harness, "moxfield", "b", now, lastCrawledUtc: startWarm ? now : null);
        var archidekt = ArchidektListing("shared");
        var archidektImporter = new CountingDeckImporter();
        archidektImporter.Decks["shared"] = [MainboardEntry("Sol Ring")];
        var moxfield = new AccountMoxfieldOwnerClient(_ => MoxfieldListing("shared"));
        var moxfieldImporter = new CountingMoxfieldDeckImporter();
        moxfieldImporter.Decks["shared"] = [MainboardEntry("Arcane Signet")];
        var logger = new CapturingLogger<CreatorProfileDeckCrawler>();
        var sut = CreateCrawler(harness, archidekt, archidektImporter, now, moxfield, moxfieldImporter, logger: logger);

        var first = await sut.CrawlAsync("snail", forceRefresh: startWarm);
        var second = await sut.CrawlAsync("snail");

        foreach (var samples in new[] { first, second })
        {
            Assert.Equal(2, samples.Count);
            Assert.All(samples, sample => Assert.Equal("shared", sample.DeckId));
            Assert.Equal(new[] { "Arcane Signet", "Sol Ring" }, samples.Select(sample => Assert.Single(sample.Entries).Name).Order(StringComparer.Ordinal));
        }

        Assert.Equal("archidekt", Assert.Single(await harness.CacheStore.GetByCreatorAsync("snail")).Platform);
        Assert.Equal(new[] { "shared", "shared" }, moxfieldImporter.ImportedDeckIds);
        Assert.Equal(1, archidekt.ListDeckSummariesCalls);
        Assert.Single(archidektImporter.ImportedDeckIds);
        var accounts = await harness.ProfileStore.ListAccountsAsync("snail");
        Assert.Equal(now, Assert.Single(accounts, account => account.IsPrimary).LastCrawledUtc);
        Assert.Null(Assert.Single(accounts, account => account.Username == "b").LastCrawledUtc);
        Assert.Equal(2, logger.Entries.Count(entry => HasState(entry, "DeckId", "shared") && HasState(entry, "Platform", "moxfield")));
    }

    /// <summary>Verifies that promotion invalidates the promoted account's warm stamp.</summary>
    [Fact]
    public async Task CrawlAsync_AfterPromotingWarmSecondary_ListsItUpstream()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now, lastCrawledUtc: now);
        await AddCrawlAccountAsync(harness, "moxfield", "b", now, lastCrawledUtc: now);
        await harness.ProfileStore.ReplacePrimaryAccountAsync("snail", "moxfield", "b", null);
        var owner = new CountingMoxfieldOwnerClient();
        var sut = CreateCrawler(harness, new CountingOwnerClient(), new CountingDeckImporter(), now, owner);

        await sut.CrawlAsync("snail");

        Assert.Equal(1, owner.ListCalls);
        Assert.Equal("b", owner.LastListUsername);
        var primary = Assert.Single(await harness.ProfileStore.ListAccountsAsync("snail"));
        Assert.True(primary.IsPrimary);
        Assert.Equal(now, primary.LastCrawledUtc);
    }

    /// <summary>Verifies that cache-only serving respects removal, deduplication, and crawl stamps.</summary>
    [Fact]
    public async Task ServeCachedAsync_StaleSurvivor_MakesZeroOwnerOrImporterCalls()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        var staleStamp = now.AddDays(-30);
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now, lastCrawledUtc: staleStamp);
        await AddCrawlAccountAsync(harness, "archidekt", "coauthor", now);
        await AddCrawlAccountAsync(harness, "archidekt", "removed", now);
        await SeedOwnedCacheAsync(harness, "archidekt", "snail", "shared", now);
        await SeedOwnedCacheAsync(harness, "archidekt", "coauthor", "shared", now);
        await SeedOwnedCacheAsync(harness, "archidekt", "removed", "shared", now);
        await SeedOwnedCacheAsync(harness, "archidekt", "removed", "removed-only", now);
        await harness.ProfileStore.RemoveAccountAsync("snail", "archidekt", "removed");
        var owner = new CountingOwnerClient();
        var importer = new CountingDeckImporter();
        var moxfieldOwner = new CountingMoxfieldOwnerClient();
        var moxfieldImporter = new CountingMoxfieldDeckImporter();
        var crawler = CreateCrawler(harness, owner, importer, now, moxfieldOwner, moxfieldImporter);

        var samples = await crawler.ServeCachedAsync("snail");

        Assert.Equal("shared", Assert.Single(samples).DeckId);
        Assert.Equal("shared", Assert.Single(await harness.CacheStore.GetByCreatorAsync("snail")).DeckId);
        Assert.Equal(0, owner.ResolveUsernameCalls);
        Assert.Equal(0, owner.ListDeckSummariesCalls);
        Assert.Equal(0, importer.ImportCalls);
        Assert.Equal(0, moxfieldOwner.ListCalls);
        Assert.Empty(moxfieldImporter.ImportedDeckIds);
        var accounts = await harness.ProfileStore.ListAccountsAsync("snail");
        Assert.Equal(staleStamp, accounts.Single(account => account.IsPrimary).LastCrawledUtc);
        Assert.Null(accounts.Single(account => account.Username == "coauthor").LastCrawledUtc);
        Assert.Equal(staleStamp, (await harness.ProfileStore.GetBySlugAsync("snail"))!.LastCrawledUtc);
    }

    /// <summary>Verifies that unsupported sources skip legacy attribution and cache serving.</summary>
    [Fact]
    public async Task ServeCachedAsync_UnsupportedPlatform_ReturnsEmpty()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now, "deckstats");
        await SeedCacheAsync(harness, "legacy", now);
        var logger = new CapturingLogger<CreatorProfileDeckCrawler>();
        var crawler = CreateCrawler(harness, new CountingOwnerClient(), new CountingDeckImporter(), now, logger: logger);

        Assert.Empty(await crawler.ServeCachedAsync("snail"));

        Assert.Null(Assert.Single(await harness.CacheStore.GetByCreatorAsync("snail")).Platform);
        Assert.Empty(await harness.CacheStore.GetMembershipsAsync("snail"));
        Assert.Contains(logger.Entries, entry => HasState(entry, "Platform", "deckstats") && HasState(entry, "CreatorSlug", "snail"));
    }

    /// <summary>Verifies that a supported secondary can crawl without attributing legacy cache rows to the unsupported primary.</summary>
    [Fact]
    public async Task CrawlAsync_UnsupportedPrimaryWithSupportedSecondary_CrawlsSecondaryOnly()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        var primaryStamp = now.AddDays(-2);
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now, "deckstats", lastCrawledUtc: primaryStamp);
        // Why: This unattributed row predates the v2 cache format and the skipped primary must leave it untouched.
        await SeedCacheAsync(harness, "legacy", primaryStamp, contentHash: "hash-legacy");
        await AddCrawlAccountAsync(harness, "moxfield", "coauthor", now);
        var logger = new CapturingLogger<CreatorProfileDeckCrawler>();
        var owner = new AccountMoxfieldOwnerClient(_ => MoxfieldListing("secondary"));
        var importer = new CountingMoxfieldDeckImporter();
        importer.Decks["secondary"] = [MainboardEntry("Arcane Signet")];
        var crawler = CreateCrawler(harness, new CountingOwnerClient(), new CountingDeckImporter(), now, owner, importer, logger: logger);

        var samples = await crawler.CrawlAsync("snail");

        var sample = Assert.Single(samples);
        Assert.Equal("secondary", sample.DeckId);
        Assert.Equal("Arcane Signet", Assert.Single(sample.Entries).Name);
        Assert.Equal("coauthor", Assert.Single(owner.ListedUsernames));
        Assert.Equal("secondary", Assert.Single(importer.ImportedDeckIds));
        var rows = await harness.CacheStore.GetByCreatorAsync("snail");
        Assert.Equal(2, rows.Count);
        var legacy = Assert.Single(rows, row => row.DeckId == "legacy");
        Assert.Null(legacy.Platform);
        Assert.Equal("hash-legacy", legacy.ContentHash);
        Assert.Equal(primaryStamp, legacy.CachedUtc);
        Assert.Equal("moxfield", Assert.Single(rows, row => row.DeckId == "secondary").Platform);
        var membership = Assert.Single(await harness.CacheStore.GetMembershipsAsync("snail"));
        Assert.Equal("coauthor", membership.AccountUsername);
        Assert.Equal("secondary", membership.DeckId);
        var accounts = await harness.ProfileStore.ListAccountsAsync("snail");
        Assert.Equal(primaryStamp, accounts.Single(account => account.IsPrimary).LastCrawledUtc);
        Assert.Equal(now, accounts.Single(account => account.Username == "coauthor").LastCrawledUtc);
        Assert.Contains(logger.Entries, entry => HasState(entry, "Platform", "deckstats") && HasState(entry, "AccountUsername", "snail"));
    }

    /// <summary>Verifies that cache-only serving returns the supported secondary's owned decks.</summary>
    [Fact]
    public async Task ServeCachedAsync_UnsupportedPrimaryWithSupportedSecondary_ServesSecondary()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now, "deckstats");
        await SeedCacheAsync(harness, "legacy", now);
        await AddCrawlAccountAsync(harness, "moxfield", "coauthor", now);
        await SeedOwnedCacheAsync(harness, "moxfield", "coauthor", "secondary", now);
        var owner = new CountingMoxfieldOwnerClient();
        var importer = new CountingMoxfieldDeckImporter();
        var crawler = CreateCrawler(harness, new CountingOwnerClient(), new CountingDeckImporter(), now, owner, importer);

        var samples = await crawler.ServeCachedAsync("snail");

        Assert.Equal("secondary", Assert.Single(samples).DeckId);
        Assert.Equal(0, owner.ListCalls);
        Assert.Empty(importer.ImportedDeckIds);
        var rows = await harness.CacheStore.GetByCreatorAsync("snail");
        Assert.Equal(2, rows.Count);
        Assert.Null(Assert.Single(rows, row => row.DeckId == "legacy").Platform);
        Assert.Equal("coauthor", Assert.Single(await harness.CacheStore.GetMembershipsAsync("snail")).AccountUsername);
        Assert.All(await harness.ProfileStore.ListAccountsAsync("snail"), account => Assert.Null(account.LastCrawledUtc));
    }

    private static Task AddCrawlAccountAsync(
        TestHarness harness, string platform, string username, DateTimeOffset now, DateTimeOffset? lastCrawledUtc = null)
        => harness.ProfileStore.AddAccountAsync(new CreatorProfileAccount
        {
            Slug = "snail",
            Platform = platform,
            Username = username,
            AddedUtc = now,
            LastCrawledUtc = lastCrawledUtc
        });

    private static async Task SeedOwnedCacheAsync(
        TestHarness harness, string platform, string username, string deckId, DateTimeOffset now)
    {
        Assert.True(await harness.CacheStore.UpsertForAccountAsync(new CreatorDeckCacheEntry
        {
            CreatorSlug = "snail",
            Platform = platform,
            DeckId = deckId,
            // Why: These fixtures represent attributed rows written by the current crawler.
            ContentHash = $"v2:hash-{deckId}",
            Size = 1,
            ConfidenceMarker = "cached",
            Entries = [MainboardEntry("Sol Ring")],
            CachedUtc = now
        }, username));
    }

    private static async Task RemoveMaterializedPrimaryAsync(TestHarness harness)
    {
        // Why: Source upsert now ensures the primary. Simulate a pre-upgrade source in the real database.
        await using var connection = new SqliteConnection($"Data Source={Path.Combine(harness.Directory, "creator-style.sqlite")};Pooling=False");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM creator_profile_account WHERE slug = 'snail' AND username = 'snail';";
        Assert.Equal(1, await command.ExecuteNonQueryAsync());
    }

    private static CountingOwnerClient ArchidektListing(params string[] deckIds)
        => new()
        {
            ResolvedUsername = "snail",
            DeckSummaries = deckIds.Select(id => new ArchidektDeckSummary { Id = id, Name = id, Size = 100 }).ToArray()
        };

    private static MoxfieldDeckListResult MoxfieldListing(params string[] deckIds)
        => new() { Decks = deckIds.Select(MoxfieldSummary).ToArray(), HasUpstreamFailure = false };

    private sealed class AccountMoxfieldOwnerClient(Func<string, MoxfieldDeckListResult> list) : IMoxfieldOwnerClient
    {
        private readonly List<string> _listedUsernames = [];

        /// <summary>Gets the account usernames requested upstream, in request order.</summary>
        public IReadOnlyList<string> ListedUsernames => _listedUsernames;

        /// <inheritdoc />
        public Task<MoxfieldDeckListResult> ListDeckSummariesAsync(string username, CancellationToken cancellationToken = default)
        {
            _listedUsernames.Add(username);
            return Task.FromResult(list(username));
        }
    }

    [Fact]
    public async Task CrawlAsync_OversizedListing_RecordsSkippedForAccount()
    {
        var now = DateTimeOffset.UtcNow;
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now);
        await SeedCrawlerSkipAsync(harness, "archidekt", "old", now);
        var owner = new CountingOwnerClient
        {
            ResolvedUsername = "snail",
            DeckSummaries = [new ArchidektDeckSummary { Id = "big", Name = "Big Deck", Size = 106 }]
        };
        var importer = new CountingDeckImporter();

        Assert.Empty(await CreateCrawler(harness, owner, importer, now).CrawlAsync("snail"));

        var skip = Assert.Single(await harness.CacheStore.GetSkippedAsync("snail"));
        Assert.Equal("big", skip.DeckId);
        Assert.Equal("archidekt", skip.Platform);
        Assert.Equal("snail", skip.AccountUsername);
        Assert.Equal("Big Deck", skip.DeckName);
        Assert.Equal("oversized", skip.Reason);
        Assert.Equal(106, skip.CardCount);
        Assert.Equal(0, importer.ImportCalls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CrawlAsync_TruncatedListing_MergesSkipped(bool upstreamFailure)
    {
        var now = DateTimeOffset.UtcNow;
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now, "moxfield");
        await SeedCrawlerSkipAsync(harness, "moxfield", "older", now);
        var owner = new CountingMoxfieldOwnerClient
        {
            Result = MoxfieldListing() with
            {
                Decks = [MoxfieldSummary("newer") with { MainboardCount = 107 }],
                IsTruncated = !upstreamFailure,
                HasUpstreamFailure = upstreamFailure
            }
        };

        await CreateCrawler(harness, new CountingOwnerClient(), new CountingDeckImporter(), now, owner).CrawlAsync("snail");

        var skips = await harness.CacheStore.GetSkippedAsync("snail");
        Assert.Equal(2, skips.Count);
        Assert.Contains(skips, skip => skip.DeckId == "older" && skip.CardCount == 106);
        Assert.Contains(skips, skip => skip.DeckId == "newer" && skip.CardCount == 107);
    }

    [Fact]
    public async Task CrawlAsync_FreshAccount_KeepsSkippedRows()
    {
        var now = DateTimeOffset.UtcNow;
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now, lastCrawledUtc: now);
        await SeedCrawlerSkipAsync(harness, "archidekt", "big", now);
        var owner = ArchidektListing();

        await CreateCrawler(harness, owner, new CountingDeckImporter(), now).CrawlAsync("snail");

        Assert.Equal("big", Assert.Single(await harness.CacheStore.GetSkippedAsync("snail")).DeckId);
        Assert.Equal(0, owner.ListDeckSummariesCalls);
    }

    [Fact]
    public async Task ServeCachedAsync_ManualDeck_AppendedOnce()
    {
        var now = DateTimeOffset.UtcNow;
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now);
        await SeedCacheAsync(harness, "account-only", now);
        await SeedCacheAsync(harness, "shared", now);
        var owner = ArchidektListing("shared");
        var importer = new CountingDeckImporter();
        var crawler = CreateCrawler(harness, owner, importer, now);
        await crawler.CrawlAsync("snail");
        await SeedCrawlerManualDeckAsync(harness, "archidekt", "shared", now);
        await SeedCrawlerManualDeckAsync(harness, "archidekt", "manual-only", now);
        var upstreamCalls = owner.ListDeckSummariesCalls;

        var samples = await crawler.ServeCachedAsync("snail");

        Assert.Equal(3, samples.Count);
        Assert.Single(samples, sample => sample.DeckId == "shared");
        Assert.Equal("manual-only", samples[^1].DeckId);
        Assert.Equal(upstreamCalls, owner.ListDeckSummariesCalls);
        Assert.Equal(0, importer.ImportCalls);
    }

    [Fact]
    public async Task CrawlAsync_ManualDeck_NotReimportedWithoutForceRefresh()
    {
        var now = DateTimeOffset.UtcNow;
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now);
        await SeedCrawlerManualDeckAsync(harness, "archidekt", "manual", now);
        var importer = new CountingDeckImporter();

        var samples = await CreateCrawler(harness, ArchidektListing(), importer, now).CrawlAsync("snail");

        Assert.Equal("manual", Assert.Single(samples).DeckId);
        Assert.Equal(0, importer.ImportCalls);
    }

    [Fact]
    public async Task CrawlAsync_ForceRefresh_ReimportsManualDeck()
    {
        var now = DateTimeOffset.UtcNow;
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now);
        await SeedCrawlerManualDeckAsync(harness, "archidekt", "manual", now.AddDays(-1), folderId: 1);
        var importer = new CountingDeckImporter();
        importer.Decks["manual"] = [MainboardEntry("Rhystic Study")];

        var samples = await CreateCrawler(harness, ArchidektListing(), importer, now).CrawlAsync("snail", forceRefresh: true);

        Assert.Equal("Rhystic Study", Assert.Single(Assert.Single(samples).Entries).Name);
        Assert.Equal(1, importer.ImportCalls);
        var row = Assert.Single(await harness.CacheStore.GetByCreatorAsync("snail"));
        Assert.Equal(now, row.CachedUtc);
        Assert.Equal(1, row.FolderId);
        Assert.Equal("Folder", row.FolderName);
    }

    [Fact]
    public async Task CrawlAsync_ManualDeckUnlisted_SurvivesPrune()
    {
        var now = DateTimeOffset.UtcNow;
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now, "moxfield");
        await SeedCacheAsync(harness, "manual", now);
        var owner = new CountingMoxfieldOwnerClient { Result = MoxfieldListing("manual") };
        await CreateCrawler(harness, new CountingOwnerClient(), new CountingDeckImporter(), now, owner).CrawlAsync("snail");
        await SeedCrawlerManualDeckAsync(harness, "moxfield", "manual", now);
        var emptyOwner = new CountingMoxfieldOwnerClient { Result = MoxfieldListing() };

        var samples = await CreateCrawler(harness, new CountingOwnerClient(), new CountingDeckImporter(), now.AddHours(2), emptyOwner)
            .CrawlAsync("snail");

        Assert.Equal("manual", Assert.Single(samples).DeckId);
        Assert.Equal("manual", Assert.Single(await harness.CacheStore.GetByCreatorAsync("snail")).DeckId);
        Assert.Empty(await harness.CacheStore.GetMembershipsAsync("snail"));
    }

    [Fact]
    public async Task ImportManualDeckAsync_ArchidektUrl_WritesManualRow()
    {
        const string url = "https://archidekt.com/decks/123/my_deck";
        var now = DateTimeOffset.UtcNow;
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now);
        var owner = ArchidektListing();
        var importer = new CountingDeckImporter { DeckName = "Imported Deck" };
        importer.Decks["123"] = [MainboardEntry("Sol Ring"), MainboardEntry("Island") with { Board = "maybeboard" }];
        var crawler = CreateCrawler(harness, owner, importer, now);

        var result = await crawler.ImportManualDeckAsync("snail", url);

        Assert.Null(result.Error);
        Assert.Equal("123", result.DeckId);
        var manual = Assert.Single(await harness.CacheStore.GetManualDecksAsync("snail"));
        Assert.Equal("123", manual.DeckId);
        Assert.Equal("archidekt", manual.Platform);
        Assert.Equal(url, manual.DeckUrl);
        var row = Assert.Single(await harness.CacheStore.GetByCreatorAsync("snail"));
        Assert.Equal("Imported Deck", row.DeckName);
        Assert.Equal(1, row.Size);
        Assert.Equal("Sol Ring", Assert.Single(row.Entries).Name);
        Assert.False(string.IsNullOrEmpty(row.ContentHash));
        Assert.Empty(await harness.CacheStore.GetMembershipsAsync("snail"));
        Assert.Equal(0, owner.ListDeckSummariesCalls);
    }

    [Fact]
    public async Task ImportManualDeckAsync_MoxfieldFallbackSource_ReturnsError()
    {
        var now = DateTimeOffset.UtcNow;
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now);
        var importer = new CountingMoxfieldDeckImporter { FallbackDeckIds = ["mox-deck"] };
        importer.Decks["mox-deck"] = [MainboardEntry("Sol Ring")];
        var crawler = CreateCrawler(harness, ArchidektListing(), new CountingDeckImporter(), now, moxfieldImporter: importer);

        var result = await crawler.ImportManualDeckAsync("snail", "https://moxfield.com/decks/mox-deck");

        Assert.Contains("fallback", Assert.IsType<string>(result.Error));
        Assert.Null(result.DeckId);
        Assert.Equal("mox-deck", Assert.Single(importer.ImportedDeckIds));
        Assert.Empty(await harness.CacheStore.GetManualDecksAsync("snail"));
        Assert.Empty(await harness.CacheStore.GetByCreatorAsync("snail"));
    }

    [Fact]
    public async Task ImportManualDeckAsync_Oversized_ReturnsErrorWritesNothing()
    {
        var now = DateTimeOffset.UtcNow;
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now);
        var importer = new CountingDeckImporter();
        importer.Decks["123"] = [MainboardEntry("Island") with { Quantity = 106 }];
        var crawler = CreateCrawler(harness, ArchidektListing(), importer, now);

        var result = await crawler.ImportManualDeckAsync("snail", "https://archidekt.com/decks/123");

        Assert.Contains("106", Assert.IsType<string>(result.Error));
        Assert.Null(result.DeckId);
        Assert.Empty(await harness.CacheStore.GetManualDecksAsync("snail"));
        Assert.Empty(await harness.CacheStore.GetByCreatorAsync("snail"));
        Assert.Empty(await harness.CacheStore.GetSkippedAsync("snail"));
    }

    [Theory]
    [InlineData("https://example.com/decks/123")]
    [InlineData("123")]
    public async Task ImportManualDeckAsync_UnknownHostOrBareId_ReturnsError(string url)
    {
        var now = DateTimeOffset.UtcNow;
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now);
        var importer = new CountingDeckImporter();
        var moxfieldImporter = new CountingMoxfieldDeckImporter();
        var crawler = CreateCrawler(harness, ArchidektListing(), importer, now, moxfieldImporter: moxfieldImporter);

        var result = await crawler.ImportManualDeckAsync("snail", url);

        Assert.NotNull(result.Error);
        Assert.Null(result.DeckId);
        Assert.Equal(0, importer.ImportCalls);
        Assert.Empty(moxfieldImporter.ImportedDeckIds);
        Assert.Empty(await harness.CacheStore.GetManualDecksAsync("snail"));
    }

    [Fact]
    public async Task CrawlAsync_ValidDeckTurnsOversized_RecordsSkipAndKeepsRow()
    {
        var now = DateTimeOffset.UtcNow;
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now);
        await SeedCacheAsync(harness, "deck", now);
        var importer = new CountingDeckImporter { DeckName = "Large Version" };
        importer.Decks["deck"] = [MainboardEntry("Island") with { Quantity = 107 }];
        var crawler = CreateCrawler(harness, ArchidektListing("deck"), importer, now);

        Assert.Empty(await crawler.CrawlAsync("snail", forceRefresh: true));

        var skip = Assert.Single(await harness.CacheStore.GetSkippedAsync("snail"));
        Assert.Equal("deck", skip.DeckId);
        Assert.Equal(107, skip.CardCount);
        Assert.Equal("Large Version", skip.DeckName);
        Assert.Equal("Sol Ring", Assert.Single(Assert.Single(await harness.CacheStore.GetByCreatorAsync("snail")).Entries).Name);
    }

    [Fact]
    public async Task CrawlAsync_TruncatedListing_ValidImportClearsOldSkip()
    {
        var now = DateTimeOffset.UtcNow;
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now, "moxfield");
        await SeedCacheAsync(harness, "deck", now);
        await SeedCrawlerSkipAsync(harness, "moxfield", "deck", now);
        var owner = new CountingMoxfieldOwnerClient { Result = MoxfieldListing("deck") with { IsTruncated = true } };
        var importer = new CountingMoxfieldDeckImporter();
        importer.Decks["deck"] = [MainboardEntry("Rhystic Study")];

        var samples = await CreateCrawler(harness, new CountingOwnerClient(), new CountingDeckImporter(), now, owner, importer)
            .CrawlAsync("snail", forceRefresh: true);

        Assert.Equal("deck", Assert.Single(samples).DeckId);
        Assert.Empty(await harness.CacheStore.GetSkippedAsync("snail"));
    }

    [Fact]
    public async Task CrawlAsync_ForceRefresh_SharedManualAccountDeck_ImportsOnce()
    {
        var now = DateTimeOffset.UtcNow;
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now);
        await SeedCrawlerManualDeckAsync(harness, "archidekt", "shared", now);
        var importer = new CountingDeckImporter();
        importer.Decks["shared"] = [MainboardEntry("Island")];

        var samples = await CreateCrawler(harness, ArchidektListing("shared"), importer, now).CrawlAsync("snail", forceRefresh: true);

        Assert.Equal("shared", Assert.Single(samples).DeckId);
        Assert.Equal(1, importer.ImportCalls);
        Assert.Equal("shared", Assert.Single(await harness.CacheStore.GetManualDecksAsync("snail")).DeckId);
    }

    [Fact]
    public async Task CrawlAsync_ManualRemovedDuringRefresh_NotResurrected()
    {
        var now = DateTimeOffset.UtcNow;
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now);
        await SeedCrawlerManualDeckAsync(harness, "moxfield", "manual", now);
        var importer = new CountingMoxfieldDeckImporter
        {
            BeforeImportAsync = async deckId => Assert.True(await harness.CacheStore.RemoveManualDeckAsync("snail", deckId))
        };
        importer.Decks["manual"] = [MainboardEntry("Island")];
        var crawler = CreateCrawler(harness, ArchidektListing(), new CountingDeckImporter(), now, moxfieldImporter: importer);

        Assert.Empty(await crawler.CrawlAsync("snail", forceRefresh: true));

        Assert.Equal("manual", Assert.Single(importer.ImportedDeckIds));
        Assert.Empty(await harness.CacheStore.GetManualDecksAsync("snail"));
        Assert.Empty(await harness.CacheStore.GetByCreatorAsync("snail"));
    }

    [Fact]
    public async Task CrawlAsync_EqualHashReuse_UpdatesChangedName()
    {
        var now = DateTimeOffset.UtcNow;
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now);
        var importer = new CountingDeckImporter();
        importer.Decks["deck"] = [MainboardEntry("Sol Ring")];
        await CreateCrawler(harness, ArchidektListing("deck"), importer, now).CrawlAsync("snail");
        var later = now.AddHours(2);
        var renamedImporter = new CountingDeckImporter { DeckName = "Renamed" };
        renamedImporter.Decks["deck"] = importer.Decks["deck"];

        await CreateCrawler(harness, ArchidektListing("deck"), renamedImporter, later).CrawlAsync("snail", forceRefresh: true);

        var row = Assert.Single(await harness.CacheStore.GetByCreatorAsync("snail"));
        Assert.Equal("Renamed", row.DeckName);
        Assert.Equal(now, row.CachedUtc);
        Assert.Equal(1, renamedImporter.ImportCalls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CrawlAsync_TruncatedEqualHashReuse_ClearsOldSkip(bool forceRefresh)
    {
        var now = DateTimeOffset.UtcNow;
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now, "moxfield");
        var owner = new CountingMoxfieldOwnerClient { Result = MoxfieldListing("deck") with { IsTruncated = true } };
        var importer = new CountingMoxfieldDeckImporter();
        importer.Decks["deck"] = [MainboardEntry("Sol Ring")];
        await CreateCrawler(harness, new CountingOwnerClient(), new CountingDeckImporter(), now, owner, importer).CrawlAsync("snail");
        await SeedCrawlerSkipAsync(harness, "moxfield", "deck", now);

        var samples = await CreateCrawler(harness, new CountingOwnerClient(), new CountingDeckImporter(), now.AddHours(2), owner, importer)
            .CrawlAsync("snail", forceRefresh);

        Assert.Equal("deck", Assert.Single(samples).DeckId);
        Assert.Empty(await harness.CacheStore.GetSkippedAsync("snail"));
        Assert.Equal(now, Assert.Single(await harness.CacheStore.GetByCreatorAsync("snail")).CachedUtc);
        Assert.Equal(forceRefresh ? 2 : 1, importer.ImportedDeckIds.Count);
    }

    [Fact]
    public async Task CrawlAsync_ManualRefreshOversized_DeckStopsCountingInCacheMeasure()
    {
        var now = DateTimeOffset.UtcNow;
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now);
        await SeedCrawlerManualDeckAsync(harness, "archidekt", "manual", now);
        var importer = new CountingDeckImporter { DeckName = "Oversized Manual" };
        importer.Decks["manual"] = [MainboardEntry("Island") with { Quantity = 106 }];
        var crawler = CreateCrawler(harness, ArchidektListing(), importer, now.AddHours(2));

        await crawler.CrawlAsync("snail", forceRefresh: true);

        var skip = Assert.Single(await harness.CacheStore.GetSkippedAsync("snail"));
        Assert.Equal(string.Empty, skip.AccountUsername);
        Assert.Equal(106, skip.CardCount);
        Assert.Equal("Oversized Manual", skip.DeckName);
        var sample = Assert.Single(await crawler.ServeCachedAsync("snail"));
        // Why: Task 3 consumes this veto when it calculates the measured deck count.
        Assert.Equal(skip.DeckId, sample.DeckId);
        Assert.Equal(skip.Platform, sample.Platform);
        Assert.Equal(now, Assert.Single(await harness.CacheStore.GetByCreatorAsync("snail")).CachedUtc);
        Assert.Equal("Sol Ring", Assert.Single(sample.Entries).Name);
    }

    [Fact]
    public async Task CrawlAsync_CompleteMoxfieldListing_StillPrunesOversizedRow()
    {
        var now = DateTimeOffset.UtcNow;
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now, "moxfield");
        await SeedCacheAsync(harness, "big", now);
        var owner = new CountingMoxfieldOwnerClient
        {
            Result = MoxfieldListing() with { Decks = [MoxfieldSummary("big") with { MainboardCount = 106 }] }
        };
        var crawler = CreateCrawler(harness, new CountingOwnerClient(), new CountingDeckImporter(), now, owner);

        Assert.Empty(await crawler.CrawlAsync("snail"));

        Assert.Empty(await harness.CacheStore.GetByCreatorAsync("snail"));
        Assert.Equal("big", Assert.Single(await harness.CacheStore.GetSkippedAsync("snail")).DeckId);
    }

    [Fact]
    public async Task CrawlAsync_ForceRefreshManualSharedDeck_KeepsFolder()
    {
        var now = DateTimeOffset.UtcNow;
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now, "moxfield");
        await SeedCrawlerManualDeckAsync(harness, "moxfield", "shared", now, folderId: 1);
        var owner = new CountingMoxfieldOwnerClient { Result = MoxfieldListing("shared") };
        var importer = new CountingMoxfieldDeckImporter();
        importer.Decks["shared"] = [MainboardEntry("Island")];

        var samples = await CreateCrawler(harness, new CountingOwnerClient(), new CountingDeckImporter(), now, owner, importer)
            .CrawlAsync("snail", forceRefresh: true);

        var sample = Assert.Single(samples);
        Assert.Equal(1, sample.FolderId);
        Assert.Equal("Folder", sample.FolderName);
        var row = Assert.Single(await harness.CacheStore.GetByCreatorAsync("snail"));
        Assert.Equal(1, row.FolderId);
        Assert.Equal("Folder", row.FolderName);
        Assert.Equal("Island", Assert.Single(row.Entries).Name);
        Assert.Equal("shared", Assert.Single(importer.ImportedDeckIds));
    }

    [Fact]
    public async Task ServeCachedAsync_SamplesCarryPlatform()
    {
        var now = DateTimeOffset.UtcNow;
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now);
        await SeedCacheAsync(harness, "account", now);
        await SeedCrawlerManualDeckAsync(harness, "moxfield", "manual", now);
        var crawler = CreateCrawler(harness, ArchidektListing(), new CountingDeckImporter(), now);

        var samples = await crawler.ServeCachedAsync("snail");

        Assert.Collection(samples,
            account =>
            {
                Assert.Equal("archidekt", account.Platform);
                Assert.Equal("account", account.DeckId);
            },
            manual =>
            {
                Assert.Equal("moxfield", manual.Platform);
                Assert.Equal("manual", manual.DeckId);
            });
    }

    [Fact]
    public async Task CrawlAsync_ListingName_StoredOnCacheRow()
    {
        var now = DateTimeOffset.UtcNow;
        await using var harness = await CreateHarnessAsync();
        await SeedSourceAsync(harness.ProfileStore, now);
        var owner = ArchidektListing("deck");
        var importer = new CountingDeckImporter();
        importer.Decks["deck"] = [MainboardEntry("Sol Ring")];
        await CreateCrawler(harness, owner, importer, now).CrawlAsync("snail");

        Assert.Equal("deck", Assert.Single(await harness.CacheStore.GetByCreatorAsync("snail")).DeckName);
        var renamed = new CountingOwnerClient
        {
            ResolvedUsername = "snail",
            DeckSummaries = [owner.DeckSummaries[0] with { Name = "Renamed in listing" }]
        };

        await CreateCrawler(harness, renamed, importer, now.AddHours(2)).CrawlAsync("snail");

        Assert.Equal("Renamed in listing", Assert.Single(await harness.CacheStore.GetByCreatorAsync("snail")).DeckName);
        Assert.Equal(1, importer.ImportCalls);
    }

    private static async Task SeedCrawlerSkipAsync(TestHarness harness, string platform, string deckId, DateTimeOffset now)
    {
        Assert.True(await harness.CacheStore.ReplaceSkippedForAccountAsync("snail", platform, "snail",
            [new CreatorSkippedDeck
            {
                Platform = platform,
                AccountUsername = "snail",
                DeckId = deckId,
                DeckName = deckId,
                CardCount = 106,
                Reason = "oversized",
                SeenUtc = now
            }], merge: true));
    }

    private static async Task SeedCrawlerManualDeckAsync(
        TestHarness harness, string platform, string deckId, DateTimeOffset now, int? folderId = null)
    {
        Assert.True(await harness.CacheStore.AddManualDeckAsync("snail", new CreatorDeckCacheEntry
        {
            CreatorSlug = "snail",
            Platform = platform,
            DeckId = deckId,
            DeckName = deckId,
            FolderId = folderId,
            FolderName = folderId is null ? null : "Folder",
            ContentHash = $"hash-{deckId}",
            Size = 1,
            ConfidenceMarker = "cached",
            Entries = [MainboardEntry("Sol Ring")],
            CachedUtc = now
        }, $"https://{platform}.com/decks/{deckId}"));
    }

    private static CreatorProfileDeckCrawler CreateCrawler(
        TestHarness harness,
        CountingOwnerClient ownerClient,
        CountingDeckImporter importer,
        DateTimeOffset now,
        IMoxfieldOwnerClient? moxfieldOwnerClient = null,
        IMoxfieldDeckImporter? moxfieldImporter = null,
        MoxfieldRequestPacer? moxfieldPacer = null,
        CapturingLogger<CreatorProfileDeckCrawler>? logger = null,
        TimeSpan? moxfieldImportTimeout = null,
        ICreatorDeckCacheStore? cacheStore = null)
    {
        return new CreatorProfileDeckCrawler(
            ownerClient,
            importer,
            moxfieldOwnerClient ?? new EmptyMoxfieldOwnerClient(),
            moxfieldImporter ?? new EmptyMoxfieldDeckImporter(),
            moxfieldPacer ?? new MoxfieldRequestPacer(TimeSpan.Zero),
            harness.ProfileStore,
            cacheStore ?? harness.CacheStore,
            harness.CacheStore,
            logger,
            freshnessWindow: TimeSpan.FromHours(1),
            nowUtc: () => now,
            moxfieldImportTimeout: moxfieldImportTimeout ?? TimeSpan.FromSeconds(60));
    }

    private static async Task SeedSourceAsync(
        ICreatorProfileSourceStore profileStore,
        DateTimeOffset now,
        string platform = "archidekt",
        DateTimeOffset? lastCrawledUtc = null)
    {
        await profileStore.UpsertAsync(new CreatorProfileSource
        {
            Slug = "snail",
            Platform = platform,
            ProfileUsername = "snail",
            FolderWeights = new Dictionary<int, double> { [1] = 1.0 },
            LastCrawledUtc = lastCrawledUtc,
            UpdatedUtc = now
        });
    }

    private static Task SeedCacheAsync(TestHarness harness, string deckId, DateTimeOffset now, string? contentHash = null)
    {
        return harness.CacheStore.UpsertAsync(new CreatorDeckCacheEntry
        {
            CreatorSlug = "snail",
            DeckId = deckId,
            ContentHash = contentHash ?? $"v2:hash-{deckId}",
            Size = 1,
            ConfidenceMarker = "cached",
            Entries = [MainboardEntry("Sol Ring")],
            CachedUtc = now
        });
    }

    private static MoxfieldDeckSummary MoxfieldSummary(string publicId)
    {
        return new MoxfieldDeckSummary
        {
            PublicId = publicId,
            Name = publicId,
            Format = "commander",
            Visibility = "public"
        };
    }

    private static bool HasState(IReadOnlyList<KeyValuePair<string, object?>> entry, string key, string value)
    {
        return entry.Any(pair => pair.Key == key && string.Equals(pair.Value?.ToString(), value, StringComparison.Ordinal));
    }

    private static MoxfieldOwnerClient CreateMoxfieldOwnerClient(StubTimestampingListingHandler handler, MoxfieldRequestPacer pacer)
    {
        var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://api2.moxfield.com/") };
        return new MoxfieldOwnerClient(new FakeResiliencePipelineProvider(), new RestClient(httpClient), pacer);
    }

    private static DeckEntry MainboardEntry(string name)
    {
        return new DeckEntry
        {
            Name = name,
            NormalizedName = name.ToLowerInvariant(),
            Quantity = 1,
            Board = "mainboard"
        };
    }

    private static DeckEntry CommanderEntry(string name)
    {
        return new DeckEntry
        {
            Name = name,
            NormalizedName = name.ToLowerInvariant(),
            Quantity = 1,
            Board = "commander"
        };
    }

    private static Task<TestHarness> CreateHarnessAsync()
    {
        var directory = Path.Combine(Path.GetTempPath(), "deckflow-95-06-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var databasePath = Path.Combine(directory, "creator-style.sqlite");
        return Task.FromResult(new TestHarness(
            directory,
            new CreatorProfileSourceStore(databasePath),
            new CreatorDeckCacheStore(databasePath)));
    }

    private sealed class EmptyMoxfieldOwnerClient : IMoxfieldOwnerClient
    {
        public Task<MoxfieldDeckListResult> ListDeckSummariesAsync(string username, CancellationToken cancellationToken = default)
            => Task.FromResult(new MoxfieldDeckListResult
            {
                Decks = [],
                HasUpstreamFailure = false,
            });
    }

    private sealed class EmptyMoxfieldDeckImporter : IMoxfieldDeckImporter
    {
        public Task<List<DeckEntry>> ImportAsync(string urlOrDeckId, CancellationToken cancellationToken = default)
            => Task.FromResult<List<DeckEntry>>([]);

        public Task<MoxfieldImportResult> ImportWithSourceAsync(string urlOrDeckId, CancellationToken cancellationToken = default)
            => Task.FromResult(new MoxfieldImportResult([], MoxfieldImportSource.Direct));
    }

    private sealed class CountingMoxfieldOwnerClient : IMoxfieldOwnerClient
    {
        public IReadOnlyList<MoxfieldDeckSummary> Decks { get; init; } = [];

        public MoxfieldDeckListResult? Result { get; init; }

        public int ListCalls { get; private set; }

        public string? LastListUsername { get; private set; }

        public Task<MoxfieldDeckListResult> ListDeckSummariesAsync(string username, CancellationToken cancellationToken = default)
        {
            ListCalls++;
            LastListUsername = username;
            return Task.FromResult(Result ?? new MoxfieldDeckListResult { Decks = Decks, HasUpstreamFailure = false });
        }
    }

    private sealed class CountingMoxfieldDeckImporter : IMoxfieldDeckImporter
    {
        public Dictionary<string, List<DeckEntry>> Decks { get; } = new(StringComparer.Ordinal);

        public HashSet<string> FallbackDeckIds { get; init; } = new(StringComparer.Ordinal);

        public Func<string, Task>? BeforeImportAsync { get; init; }

        public List<string> ImportedDeckIds { get; } = [];

        public List<TimeSpan> ImportTimestamps { get; } = [];

        public Task<List<DeckEntry>> ImportAsync(string urlOrDeckId, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(Import(urlOrDeckId).Entries);
        }

        public async Task<MoxfieldImportResult> ImportWithSourceAsync(string urlOrDeckId, CancellationToken cancellationToken = default)
        {
            if (BeforeImportAsync is not null)
            {
                await BeforeImportAsync(urlOrDeckId);
            }

            return Import(urlOrDeckId);
        }

        private MoxfieldImportResult Import(string deckId)
        {
            ImportedDeckIds.Add(deckId);
            ImportTimestamps.Add(TimeSpan.FromTicks(Stopwatch.GetTimestamp() * TimeSpan.TicksPerSecond / Stopwatch.Frequency));
            if (!Decks.TryGetValue(deckId, out var entries))
            {
                throw new InvalidOperationException($"Unknown Moxfield deck {deckId}.");
            }

            return new MoxfieldImportResult(entries, FallbackDeckIds.Contains(deckId) ? MoxfieldImportSource.CommanderSpellbookFallback : MoxfieldImportSource.Direct);
        }
    }

    private sealed class NeverCompletingMoxfieldDeckImporter : IMoxfieldDeckImporter
    {
        public Task<List<DeckEntry>> ImportAsync(string urlOrDeckId, CancellationToken cancellationToken = default) =>
            Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ContinueWith(_ => new List<DeckEntry>(), TaskScheduler.Default);

        public async Task<MoxfieldImportResult> ImportWithSourceAsync(string urlOrDeckId, CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            throw new InvalidOperationException("Cancellation must interrupt the import.");
        }
    }

    private sealed class HttpCancellationMoxfieldDeckImporter : IMoxfieldDeckImporter
    {
        public Task<List<DeckEntry>> ImportAsync(string urlOrDeckId, CancellationToken cancellationToken = default) => Task.FromResult<List<DeckEntry>>([]);

        public async Task<MoxfieldImportResult> ImportWithSourceAsync(string urlOrDeckId, CancellationToken cancellationToken = default)
        {
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                // The real RestSharp transport surfaces header-stall cancellation as HttpRequestException.
            }
            throw new HttpRequestException("Moxfield request cancelled after a header stall.");
        }
    }

    private sealed class StubTimestampingListingHandler : HttpMessageHandler
    {
        private readonly string _body;

        public StubTimestampingListingHandler(string body)
        {
            _body = body;
        }

        public int CallCount { get; private set; }

        public List<TimeSpan> ResponseTimestamps { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CallCount++;
            ResponseTimestamps.Add(TimeSpan.FromTicks(Stopwatch.GetTimestamp() * TimeSpan.TicksPerSecond / Stopwatch.Frequency));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(_body) });
        }
    }

    private sealed class CountingOwnerClient : IArchidektOwnerClient
    {
        public string? ResolvedUsername { get; init; }

        public IReadOnlyList<ArchidektDeckSummary> DeckSummaries { get; init; } = [];

        public ArchidektDeckListResult? DeckListResult { get; init; }

        public int ResolveUsernameCalls { get; private set; }

        public int ListDeckSummariesCalls { get; private set; }

        public string? LastListUsername { get; private set; }

        public Task<string?> ResolveUsernameAsync(string usernameOrUrl, CancellationToken cancellationToken = default)
        {
            ResolveUsernameCalls++;
            return Task.FromResult(ResolvedUsername);
        }

        public Task<ArchidektDeckListResult> ListDeckSummariesAsync(string ownerUsername, CancellationToken cancellationToken = default)
        {
            ListDeckSummariesCalls++;
            LastListUsername = ownerUsername;
            return Task.FromResult(DeckListResult ?? new ArchidektDeckListResult
            {
                Decks = DeckSummaries,
                HasUpstreamFailure = false
            });
        }
    }

    private sealed class CountingDeckImporter : IArchidektDeckImporter
    {
        public Dictionary<string, List<DeckEntry>> Decks { get; } = new(StringComparer.Ordinal);

        public List<string> ImportedDeckIds { get; } = [];

        public int ImportCalls => ImportedDeckIds.Count;

        public string? DeckName { get; init; }

        public async Task<ArchidektDeckImportResult> ImportWithNameAsync(string urlOrDeckId, CancellationToken cancellationToken = default)
        {
            var entries = await ImportAsync(urlOrDeckId, cancellationToken);
            return new ArchidektDeckImportResult(entries, null) { DeckName = DeckName };
        }

        public Task<List<DeckEntry>> ImportAsync(string urlOrDeckId, CancellationToken ct = default)
        {
            ImportedDeckIds.Add(urlOrDeckId);
            if (!Decks.TryGetValue(urlOrDeckId, out var deck))
            {
                throw new InvalidOperationException($"Missing fake deck: {urlOrDeckId}");
            }

            return Task.FromResult(deck);
        }
    }

    private sealed class RecordingCreatorDeckCacheStore(ICreatorDeckCacheStore store) : ICreatorDeckCacheStore
    {
        private readonly List<IReadOnlyList<string>> _attributionBatches = [];

        /// <summary>Gets the submitted deck IDs for each attribution call.</summary>
        public IReadOnlyList<IReadOnlyList<string>> AttributionBatches => _attributionBatches;

        Task ICreatorDeckCacheStore.AttributeAsync(
            string creatorSlug, string platform, string accountUsername, IReadOnlyCollection<string> deckIds, CancellationToken cancellationToken)
        {
            _attributionBatches.Add(deckIds.ToArray());
            return store.AttributeAsync(creatorSlug, platform, accountUsername, deckIds, cancellationToken);
        }

        Task ICreatorDeckCacheStore.EnsureSchemaAsync(CancellationToken cancellationToken)
            => store.EnsureSchemaAsync(cancellationToken);

        Task ICreatorDeckCacheStore.UpsertAsync(CreatorDeckCacheEntry entry, CancellationToken cancellationToken)
            => store.UpsertAsync(entry, cancellationToken);

        Task<IReadOnlyDictionary<string, int>> ICreatorDeckCacheStore.CountByCreatorAsync(CancellationToken cancellationToken)
            => store.CountByCreatorAsync(cancellationToken);

        Task<IReadOnlyList<CreatorDeckCacheEntry>> ICreatorDeckCacheStore.GetByCreatorAsync(string creatorSlug, CancellationToken cancellationToken)
            => store.GetByCreatorAsync(creatorSlug, cancellationToken);

        Task<string?> ICreatorDeckCacheStore.GetContentHashAsync(string creatorSlug, string deckId, CancellationToken cancellationToken)
            => store.GetContentHashAsync(creatorSlug, deckId, cancellationToken);

        Task<int> ICreatorDeckCacheStore.DeleteExceptAsync(string creatorSlug, IReadOnlyCollection<string> keepDeckIds, CancellationToken cancellationToken)
            => store.DeleteExceptAsync(creatorSlug, keepDeckIds, cancellationToken);

        Task<IReadOnlyList<CreatorDeckMembership>> ICreatorDeckCacheStore.GetMembershipsAsync(string creatorSlug, CancellationToken cancellationToken)
            => store.GetMembershipsAsync(creatorSlug, cancellationToken);

        Task ICreatorDeckCacheStore.ClaimLegacyRowsAsync(string creatorSlug, string primaryPlatform, string primaryUsername, CancellationToken cancellationToken)
            => store.ClaimLegacyRowsAsync(creatorSlug, primaryPlatform, primaryUsername, cancellationToken);

        Task<bool> ICreatorDeckCacheStore.UpsertForAccountAsync(CreatorDeckCacheEntry entry, string accountUsername, CancellationToken cancellationToken)
            => store.UpsertForAccountAsync(entry, accountUsername, cancellationToken);

        Task<int> ICreatorDeckCacheStore.PruneAccountAsync(
            string creatorSlug, string platform, string accountUsername, IReadOnlyCollection<string> keepDeckIds, CancellationToken cancellationToken)
            => store.PruneAccountAsync(creatorSlug, platform, accountUsername, keepDeckIds, cancellationToken);

        Task<int> ICreatorDeckCacheStore.DeleteByCreatorAsync(CreatorIdentity identity, CancellationToken cancellationToken)
            => store.DeleteByCreatorAsync(identity, cancellationToken);
    }

    private sealed class TestHarness(string directory, CreatorProfileSourceStore profileStore, CreatorDeckCacheStore cacheStore) : IAsyncDisposable
    {
        public string Directory { get; } = directory;

        public CreatorProfileSourceStore ProfileStore { get; } = profileStore;

        public CreatorDeckCacheStore CacheStore { get; } = cacheStore;

        public ValueTask DisposeAsync()
        {
            try
            {
                if (System.IO.Directory.Exists(Directory))
                {
                    System.IO.Directory.Delete(Directory, recursive: true);
                }
            }
            catch
            {
            }

            return ValueTask.CompletedTask;
        }
    }
}
