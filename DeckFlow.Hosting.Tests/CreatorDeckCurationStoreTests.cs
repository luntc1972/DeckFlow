using DeckFlow.Core.Content;
using Microsoft.Data.Sqlite;
using Xunit;

namespace DeckFlow.Core.Tests;

public sealed class CreatorDeckCurationStoreTests : IDisposable
{
    private const string Slug = "creator-a";
    private const string Platform = "moxfield";
    private const string OtherPlatform = "archidekt";
    private const string DeckId = "d1";
    private const string Url = "https://moxfield.com/decks/d1";
    private static readonly DateTimeOffset Timestamp = DateTimeOffset.Parse("2026-12-12T12:00:00Z");
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"creator-curation-test-{Guid.NewGuid():N}.db");
    private readonly CreatorDeckCacheStore _cache;
    private readonly ICreatorDeckCurationStore _curation;

    public CreatorDeckCurationStoreTests()
    {
        _cache = new CreatorDeckCacheStore(_dbPath);
        _curation = _cache;
    }

    public void Dispose()
    {
        using var connection = new SqliteConnection($"Data Source={_dbPath}");
        SqliteConnection.ClearPool(connection);
        File.Delete(_dbPath);
    }

    [Fact]
    public async Task SetIncludedOverrideAsync_NoCacheRow_ReturnsFalse()
    {
        Assert.False(await _curation.SetIncludedOverrideAsync(Slug, DeckId, true));
        Assert.Empty(await _curation.GetSelectionsAsync(Slug));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [InlineData(null)]
    public async Task SetIncludedOverrideAsync_RoundTripsTrueFalseNull(bool? included)
    {
        await _cache.UpsertAsync(Entry());
        Assert.True(await _curation.SetIncludedOverrideAsync(Slug, DeckId, true));
        Assert.True(await _curation.SetIncludedOverrideAsync(Slug, DeckId, included));

        var actual = Assert.Single(await _curation.GetSelectionsAsync(Slug));
        Assert.Equal(DeckId, actual.DeckId);
        Assert.Equal(Platform, actual.Platform);
        Assert.Equal(included, actual.IncludedOverride);
    }

    [Fact]
    public async Task ReplaceAutoExclusionsAsync_ClearsUnlistedReasonsKeepsOverrides()
    {
        await _cache.UpsertAsync(Entry());
        await _cache.UpsertAsync(Entry("d2"));
        Assert.True(await _curation.SetIncludedOverrideAsync(Slug, DeckId, false));
        await _curation.ReplaceAutoExclusionsAsync(Slug, [(Platform, DeckId, "old")]);

        await _curation.ReplaceAutoExclusionsAsync(Slug, [(Platform, "d2", "new"), (OtherPlatform, DeckId, "wrong platform"), (Platform, "missing", "missing")]);

        Assert.Collection(await _curation.GetSelectionsAsync(Slug),
            first =>
            {
                Assert.Equal(DeckId, first.DeckId);
                Assert.False(first.IncludedOverride);
                Assert.Null(first.AutoExclusionReason);
            },
            second =>
            {
                Assert.Equal("d2", second.DeckId);
                Assert.Null(second.IncludedOverride);
                Assert.Equal("new", second.AutoExclusionReason);
            });
    }

    [Fact]
    public async Task AddManualDeckAsync_NewDeck_WritesRowAndManualWithoutAccount()
    {
        Assert.True(await _curation.AddManualDeckAsync(Slug, Entry(), Url));

        Assert.Equal(Entry().ContentHash, Assert.Single(await _cache.GetByCreatorAsync(Slug)).ContentHash);
        var manual = Assert.Single(await _curation.GetManualDecksAsync(Slug));
        Assert.Equal(DeckId, manual.DeckId);
        Assert.Equal(Platform, manual.Platform);
        Assert.Equal(Url, manual.DeckUrl);
        Assert.Empty(await _cache.GetMembershipsAsync(Slug));
    }

    [Fact]
    public async Task AddManualDeckAsync_OtherPlatformRow_ReturnsFalseWritesNothing()
    {
        await _cache.UpsertAsync(Entry() with { Platform = OtherPlatform, DeckName = "Original" });

        Assert.False(await _curation.AddManualDeckAsync(Slug, Entry() with { DeckName = "Replacement" }, Url));

        var cache = Assert.Single(await _cache.GetByCreatorAsync(Slug));
        Assert.Equal(OtherPlatform, cache.Platform);
        Assert.Equal("Original", cache.DeckName);
        Assert.Empty(await _curation.GetManualDecksAsync(Slug));
    }

    [Fact]
    public async Task AddManualDeckAsync_AccountListedDeck_AddsManualKeepsMembership()
    {
        Assert.True(await _cache.UpsertForAccountAsync(Entry(), "alice"));
        Assert.True(await _curation.AddManualDeckAsync(Slug, Entry(), Url));

        Assert.Equal(DeckId, Assert.Single(await _curation.GetManualDecksAsync(Slug)).DeckId);
        Assert.Equal("alice", Assert.Single(await _cache.GetMembershipsAsync(Slug)).AccountUsername);
    }

    [Fact]
    public async Task PruneAccountAsync_ManualDeckLastMembership_KeepsRow()
    {
        Assert.True(await _cache.UpsertForAccountAsync(Entry(), "alice"));
        Assert.True(await _curation.AddManualDeckAsync(Slug, Entry(), Url));
        await SeedSelectionsAndMetricsAsync();

        Assert.Equal(0, await _cache.PruneAccountAsync(Slug, Platform, "alice", []));

        Assert.Empty(await _cache.GetMembershipsAsync(Slug));
        Assert.Single(await _cache.GetByCreatorAsync(Slug));
        Assert.Single(await _curation.GetManualDecksAsync(Slug));
        Assert.Single(await _curation.GetSelectionsAsync(Slug));
        Assert.Single(await _curation.GetDeckMetricsAsync(Slug));
    }

    [Fact]
    public async Task DeleteAccountAsync_ManualDeck_KeepsRow()
    {
        var source = await SeedAccountsAsync();
        Assert.True(await _cache.UpsertForAccountAsync(Entry(), "alice"));
        Assert.True(await _curation.AddManualDeckAsync(Slug, Entry(), Url));

        Assert.True(await source.RemoveAccountAsync(Slug, Platform, "alice"));

        Assert.Empty(await _cache.GetMembershipsAsync(Slug));
        Assert.Single(await _cache.GetByCreatorAsync(Slug));
        Assert.Single(await _curation.GetManualDecksAsync(Slug));
    }

    [Fact]
    public async Task RemoveManualDeckAsync_NoMembership_DeletesRowSelectionAndMetrics()
    {
        Assert.True(await _curation.AddManualDeckAsync(Slug, Entry(), Url));
        await SeedSelectionsAndMetricsAsync();

        Assert.True(await _curation.RemoveManualDeckAsync(Slug, DeckId));

        Assert.Empty(await _curation.GetManualDecksAsync(Slug));
        await AssertCacheAndCurationDeletedAsync();
    }

    [Fact]
    public async Task RemoveManualDeckAsync_WithMembership_KeepsRowAndSelection()
    {
        Assert.True(await _cache.UpsertForAccountAsync(Entry(), "alice"));
        Assert.True(await _curation.AddManualDeckAsync(Slug, Entry(), Url));
        await SeedSelectionsAndMetricsAsync();

        Assert.True(await _curation.RemoveManualDeckAsync(Slug, DeckId));

        Assert.Empty(await _curation.GetManualDecksAsync(Slug));
        Assert.Single(await _cache.GetByCreatorAsync(Slug));
        Assert.Single(await _cache.GetMembershipsAsync(Slug));
        Assert.Single(await _curation.GetSelectionsAsync(Slug));
        Assert.Single(await _curation.GetDeckMetricsAsync(Slug));
    }

    [Fact]
    public async Task PruneAccountAsync_DeletedRow_CascadesSelectionAndMetrics()
    {
        Assert.True(await _cache.UpsertForAccountAsync(Entry(), "alice"));
        await SeedSelectionsAndMetricsAsync();

        Assert.Equal(1, await _cache.PruneAccountAsync(Slug, Platform, "alice", []));

        await AssertCacheAndCurationDeletedAsync();
    }

    [Fact]
    public async Task DeleteExceptAsync_CascadesSelectionAndMetrics()
    {
        Assert.True(await _cache.UpsertForAccountAsync(Entry(), "alice"));
        await SeedSelectionsAndMetricsAsync();

        Assert.Equal(1, await _cache.DeleteExceptAsync(Slug, ["other"]));

        Assert.Empty(await _cache.GetMembershipsAsync(Slug));
        await AssertCacheAndCurationDeletedAsync();
    }

    [Fact]
    public async Task ReplaceSkippedForAccountAsync_AccountRemoved_ReturnsFalse()
    {
        var source = await SeedAccountsAsync();
        Assert.True(await source.RemoveAccountAsync(Slug, Platform, "alice"));

        Assert.False(await _curation.ReplaceSkippedForAccountAsync(Slug, Platform, "alice", [Skip()], merge: false));

        Assert.Empty(await _curation.GetSkippedAsync(Slug));
    }

    [Fact]
    public async Task UpsertForAccountAsync_ClearsSkippedRowForDeck()
    {
        await SeedAccountsAsync();
        Assert.True(await _curation.ReplaceSkippedForAccountAsync(Slug, Platform, "bob", [Skip(), Skip("d2")], merge: false));

        Assert.True(await _cache.UpsertForAccountAsync(Entry(), "alice"));

        Assert.Equal("d2", Assert.Single(await _curation.GetSkippedAsync(Slug)).DeckId);
    }

    [Fact]
    public async Task AddManualDeckAsync_KeepsExistingFolderFields()
    {
        await _cache.UpsertAsync(Entry() with { FolderId = 12, FolderName = "Original" });

        Assert.True(await _curation.AddManualDeckAsync(Slug, Entry() with { FolderId = 13, FolderName = "Replacement" }, Url));

        var cache = Assert.Single(await _cache.GetByCreatorAsync(Slug));
        Assert.Equal(12, cache.FolderId);
        Assert.Equal("Original", cache.FolderName);
    }

    [Fact]
    public async Task RefreshManualDeckAsync_ManualRowRemoved_ReturnsFalseWritesNothing()
    {
        Assert.True(await _cache.UpsertForAccountAsync(Entry(), "alice"));
        Assert.True(await _curation.AddManualDeckAsync(Slug, Entry(), Url));
        Assert.True(await _curation.RemoveManualDeckAsync(Slug, DeckId));

        Assert.False(await _curation.RefreshManualDeckAsync(Slug, Entry() with { ContentHash = "stale refresh" }));

        Assert.Equal(Entry().ContentHash, Assert.Single(await _cache.GetByCreatorAsync(Slug)).ContentHash);
        Assert.Empty(await _curation.GetManualDecksAsync(Slug));
    }

    [Fact]
    public async Task DeleteExceptAsync_EmptyKeep_KeepsManualDecks()
    {
        Assert.True(await _curation.AddManualDeckAsync(Slug, Entry(), Url));
        Assert.True(await _cache.UpsertForAccountAsync(Entry(), "alice"));
        await _cache.UpsertAsync(Entry("d2"));
        await SeedSelectionsAndMetricsAsync();

        Assert.Equal(1, await _cache.DeleteExceptAsync(Slug, []));

        Assert.Equal(DeckId, Assert.Single(await _cache.GetByCreatorAsync(Slug)).DeckId);
        Assert.Single(await _cache.GetMembershipsAsync(Slug));
        Assert.Single(await _curation.GetManualDecksAsync(Slug));
        Assert.Single(await _curation.GetSelectionsAsync(Slug));
        Assert.Single(await _curation.GetDeckMetricsAsync(Slug));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Original")]
    [InlineData("New")]
    public async Task MarkValidAsync_ClearsSkipKeepsCachedUtcAndHash(string? name)
    {
        await SeedAccountsAsync();
        var entry = Entry() with { DeckName = "Original" };
        Assert.True(await _cache.UpsertForAccountAsync(entry, "alice"));
        Assert.True(await _curation.ReplaceSkippedForAccountAsync(Slug, Platform, "bob", [Skip()], merge: true));

        await _curation.MarkValidAsync(Slug, Platform, DeckId, name);

        Assert.Empty(await _curation.GetSkippedAsync(Slug));
        var cache = Assert.Single(await _cache.GetByCreatorAsync(Slug));
        Assert.Equal(name ?? entry.DeckName, cache.DeckName);
        Assert.Equal(entry.ContentHash, cache.ContentHash);
        Assert.Equal(entry.CachedUtc, cache.CachedUtc);
    }

    [Fact]
    public async Task RefreshManualDeckAsync_KeepsFolderFields()
    {
        Assert.True(await _curation.AddManualDeckAsync(Slug, Entry() with { FolderId = 12, FolderName = "Original" }, Url));
        Assert.True(await _curation.ReplaceSkippedForAccountAsync(Slug, Platform, "", [Skip()], merge: true));

        Assert.True(await _curation.RefreshManualDeckAsync(Slug, Entry() with { FolderId = 13, ContentHash = "refreshed" }));

        var cache = Assert.Single(await _cache.GetByCreatorAsync(Slug));
        Assert.Equal(12, cache.FolderId);
        Assert.Equal("Original", cache.FolderName);
        Assert.Equal("refreshed", cache.ContentHash);
        Assert.Empty(await _curation.GetSkippedAsync(Slug));
    }

    [Fact]
    public async Task ReplaceDeckMetricsAsync_DeckReplacedOnOtherPlatform_WritesNothingForIt()
    {
        await _cache.UpsertAsync(Entry());
        await _curation.ReplaceDeckMetricsAsync(Slug, [Metric()]);
        Assert.Equal(1, await _cache.DeleteExceptAsync(Slug, []));
        await _cache.UpsertAsync(Entry() with { Platform = OtherPlatform });

        await _curation.ReplaceDeckMetricsAsync(Slug, [Metric()]);

        Assert.Empty(await _curation.GetDeckMetricsAsync(Slug));
        Assert.Equal(0L, await CountMetricsAsync());
    }

    [Fact]
    public async Task RemoveManualDeckAsync_DeletesManualSkipRow()
    {
        await SeedAccountsAsync();
        Assert.True(await _cache.UpsertForAccountAsync(Entry(), "alice"));
        Assert.False(await _curation.ReplaceSkippedForAccountAsync(Slug, Platform, "", [Skip()], merge: true));
        Assert.True(await _curation.AddManualDeckAsync(Slug, Entry(), Url));
        Assert.True(await _curation.ReplaceSkippedForAccountAsync(Slug, Platform, "", [Skip()], merge: true));
        Assert.Equal("", Assert.Single(await _curation.GetSkippedAsync(Slug)).AccountUsername);

        Assert.True(await _curation.RemoveManualDeckAsync(Slug, DeckId));

        Assert.Empty(await _curation.GetSkippedAsync(Slug));
        Assert.False(await _curation.ReplaceSkippedForAccountAsync(Slug, Platform, "", [Skip()], merge: true));
        Assert.Single(await _cache.GetByCreatorAsync(Slug));
    }

    [Fact]
    public async Task ReplaceSkippedForAccountAsync_ReplaceVsMerge()
    {
        await SeedAccountsAsync();
        Assert.True(await _curation.ReplaceSkippedForAccountAsync(Slug, Platform, "ALICE", [Skip(), Skip("d2")], merge: false));
        Assert.True(await _curation.ReplaceSkippedForAccountAsync(Slug, Platform, "alice", [Skip() with { CardCount = 120 }], merge: true));

        Assert.Collection(await _curation.GetSkippedAsync(Slug),
            first => Assert.Equal(120, first.CardCount),
            second => Assert.Equal("d2", second.DeckId));

        Assert.True(await _curation.ReplaceSkippedForAccountAsync(Slug, Platform, "alice", [Skip("d3")], merge: false));
        Assert.Equal("d3", Assert.Single(await _curation.GetSkippedAsync(Slug)).DeckId);
    }

    [Fact]
    public async Task DeleteAccountAsync_RemovesThatAccountsSkippedRows()
    {
        var source = await SeedAccountsAsync();
        Assert.True(await _curation.ReplaceSkippedForAccountAsync(Slug, Platform, "alice", [Skip(), Skip("d2")], merge: false));
        Assert.True(await _curation.ReplaceSkippedForAccountAsync(Slug, Platform, "bob", [Skip() with { SeenUtc = Timestamp.AddMinutes(1) }], merge: false));

        Assert.Collection(await _curation.GetSkippedAsync(Slug),
            first => Assert.Equal("bob", first.AccountUsername),
            second => Assert.Equal("d2", second.DeckId));
        Assert.True(await source.RemoveAccountAsync(Slug, Platform, "alice"));
        Assert.Equal("bob", Assert.Single(await _curation.GetSkippedAsync(Slug)).AccountUsername);
        Assert.True(await _curation.ReplaceSkippedForAccountAsync(Slug, Platform, "bob", [], merge: false));
        Assert.Empty(await _curation.GetSkippedAsync(Slug));
    }

    [Fact]
    public async Task ReplaceDeckMetricsAsync_ReplacesSlugRowsOnly()
    {
        const string control = "creator-b";
        await _cache.UpsertAsync(Entry());
        await _cache.UpsertAsync(Entry() with { CreatorSlug = control });
        await _curation.ReplaceDeckMetricsAsync(Slug, [Metric(), Metric() with { Metric = "draw" }]);
        await _curation.ReplaceDeckMetricsAsync(control, [Metric()]);

        var replacement = Metric() with { Value = 5.5, MeasuredUtc = Timestamp.AddMinutes(5) };
        await _curation.ReplaceDeckMetricsAsync(Slug, [replacement]);

        Assert.Equal(replacement, Assert.Single(await _curation.GetDeckMetricsAsync(Slug)));
        Assert.Equal(Metric(), Assert.Single(await _curation.GetDeckMetricsAsync(control)));
    }

    private async Task<CreatorProfileSourceStore> SeedAccountsAsync()
    {
        var source = new CreatorProfileSourceStore(_dbPath);
        await source.UpsertAsync(new CreatorProfileSource
        {
            Slug = Slug,
            Platform = Platform,
            ProfileUsername = "alice",
            UpdatedUtc = Timestamp
        });
        await source.AddAccountAsync(new CreatorProfileAccount
        {
            Slug = Slug,
            Platform = Platform,
            Username = "bob",
            AddedUtc = Timestamp
        });
        return source;
    }

    private async Task SeedSelectionsAndMetricsAsync()
    {
        Assert.True(await _curation.SetIncludedOverrideAsync(Slug, DeckId, true));
        await _curation.ReplaceDeckMetricsAsync(Slug, [Metric()]);
        Assert.Equal(1L, await CountMetricsAsync());
    }

    private async Task AssertCacheAndCurationDeletedAsync()
    {
        Assert.Empty(await _cache.GetByCreatorAsync(Slug));
        Assert.Empty(await _curation.GetSelectionsAsync(Slug));
        // Why: the read joins cache rows, so use the table to detect dangling metrics.
        Assert.Equal(0L, await CountMetricsAsync());
    }

    private async Task<long> CountMetricsAsync()
    {
        await using var connection = new SqliteConnection($"Data Source={_dbPath}");
        await connection.OpenAsync();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM creator_deck_metric;";
        return (long)(await command.ExecuteScalarAsync())!;
    }

    private static CreatorDeckCacheEntry Entry(string deckId = DeckId) => new()
    {
        CreatorSlug = Slug,
        DeckId = deckId,
        Platform = Platform,
        ContentHash = $"hash-{deckId}",
        Size = 100,
        ConfidenceMarker = "measured",
        Entries = [],
        CachedUtc = Timestamp
    };

    private static CreatorSkippedDeck Skip(string deckId = DeckId) => new()
    {
        DeckId = deckId,
        Platform = Platform,
        DeckName = "Oversized deck",
        CardCount = 110,
        Reason = "oversized",
        SeenUtc = Timestamp
    };

    private static CreatorDeckMetricValue Metric() => new()
    {
        DeckId = DeckId,
        Platform = Platform,
        Metric = "ramp",
        Value = 4.25,
        MeasuredUtc = Timestamp
    };
}
