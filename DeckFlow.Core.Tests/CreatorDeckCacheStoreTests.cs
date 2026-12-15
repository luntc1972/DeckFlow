using System.IO;
using DeckFlow.Core.Content;
using DeckFlow.Core.Models;
using DeckFlow.Core.Storage;
using Microsoft.Data.Sqlite;

namespace DeckFlow.Core.Tests;

public sealed class CreatorDeckCacheStoreTests : IDisposable
{
    private static void ClearPool(string path) => SqliteConnection.ClearPool(new SqliteConnection($"Data Source={Path.GetFullPath(path)}"));
    private static readonly DateTimeOffset CachedUtc = DateTimeOffset.Parse("2026-07-11T18:05:00Z");
    private readonly string _dbPath;
    private readonly CreatorDeckCacheStore _store;

    public CreatorDeckCacheStoreTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"creator-deck-cache-test-{Guid.NewGuid():N}.db");
        _store = new CreatorDeckCacheStore(_dbPath);
    }

    public void Dispose()
    {
        if (File.Exists(_dbPath))
        {
            ClearPool(_dbPath);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            File.Delete(_dbPath);
        }
    }

    /// <summary>Verifies that Oracle tags survive reopening the store and resolve case-insensitively.</summary>
    [Fact]
    public async Task CardTags_RoundTripAcrossStores_CaseInsensitive()
    {
        await _store.SaveAsync("Éowyn, Shieldmaiden", ["ramp", "draw"], CachedUtc);

        var reopenedStore = new CreatorDeckCacheStore(_dbPath);
        var result = await reopenedStore.GetAsync(["éOWYN, SHIELDMAIDEN", "Missing Card"], CachedUtc);

        Assert.Single(result);
        Assert.Equal(["ramp", "draw"], result["éowyn, shieldmaiden"]);
    }

    /// <summary>Verifies that results older than the inclusive cutoff are excluded from a batch.</summary>
    [Fact]
    public async Task CardTags_GetAsync_ExcludesStaleRows()
    {
        await _store.SaveAsync("Fresh Card", ["draw"], CachedUtc.ToOffset(TimeSpan.FromHours(2)));
        await _store.SaveAsync("Stale Card", ["ramp"], CachedUtc.AddTicks(-1));

        var result = await _store.GetAsync(["Fresh Card", "Stale Card"], CachedUtc);

        Assert.Single(result);
        Assert.Equal(["draw"], result["Fresh Card"]);
    }

    /// <summary>Verifies inclusive UTC filtering and that a refreshed row counts without adding a row.</summary>
    [Fact]
    public async Task CardTags_CountFetchedSinceAsync_IncludesBoundaryAndRefetchedRows()
    {
        await _store.SaveAsync("Stale Card", ["ramp"], CachedUtc.AddTicks(-1));
        await _store.SaveAsync("Boundary Card", ["draw"], CachedUtc);
        await _store.SaveAsync("New Card", ["draw"], CachedUtc.AddTicks(1));

        var since = CachedUtc.ToOffset(TimeSpan.FromHours(2));
        Assert.Equal(2, await _store.CountFetchedSinceAsync(since));

        await _store.SaveAsync("STALE CARD", ["draw"], CachedUtc.AddTicks(2));

        Assert.Equal(3, await _store.CountFetchedSinceAsync(since));
        Assert.Equal(3, await _store.CountFetchedSinceAsync(CachedUtc.AddDays(-1)));
    }

    /// <summary>Verifies that an upsert replaces both tags and the fetched timestamp.</summary>
    [Fact]
    public async Task CardTags_SaveAsync_OverwritesTagsAndTimestamp()
    {
        await _store.SaveAsync("Test Card", ["ramp"], CachedUtc);
        await _store.SaveAsync("TEST CARD", ["draw"], CachedUtc.AddDays(1));

        var result = await _store.GetAsync(["Test Card"], CachedUtc.AddDays(1));

        Assert.Single(result);
        Assert.Equal(["draw"], result["Test Card"]);
    }

    [Fact]
    public async Task UpsertAsync_ThenGetByCreator_RoundTripsMultiDeckSet()
    {
        var expected = CreateDeckSet("snail");

        foreach (var entry in expected)
        {
            await _store.UpsertAsync(entry);
        }

        var actual = await _store.GetByCreatorAsync("snail");

        Assert.Equal(expected.Count, actual.Count);
        for (var i = 0; i < expected.Count; i++)
        {
            AssertEntriesEqual(expected[i], actual[i]);
        }
    }

    [Fact]
    public async Task GetByCreatorAsync_EntriesJson_RoundTripsFieldForField()
    {
        var expected = CreateEntry(
            "entries-fidelity",
            "deck-1",
            "hash-a",
            901,
            "Current",
            100,
            "measured",
            CachedUtc,
            CreateEntries());

        await _store.UpsertAsync(expected);

        var actual = Assert.Single(await _store.GetByCreatorAsync(expected.CreatorSlug));

        AssertEntriesEqual(expected, actual);
        AssertDeckEntriesEqual(expected.Entries, actual.Entries);
    }

    [Fact]
    public async Task GetContentHashAsync_ReturnsStoredHashForHitAndNullForMiss()
    {
        var expected = CreateEntry(
            "hash-check",
            "deck-42",
            "canonical-hash-42",
            303,
            "Secondary",
            99,
            "deduped",
            CachedUtc,
            CreateEntries());

        await _store.UpsertAsync(expected);

        var hit = await _store.GetContentHashAsync(expected.CreatorSlug, expected.DeckId);
        var miss = await _store.GetContentHashAsync(expected.CreatorSlug, "missing-deck");

        Assert.Equal(expected.ContentHash, hit);
        Assert.Null(miss);
    }

    [Fact]
    public async Task GetByCreatorAsync_ScopesRowsByCreatorSlug()
    {
        var creatorA = CreateEntry(
            "creator-a",
            "deck-1",
            "hash-a",
            null,
            null,
            100,
            "measured",
            CachedUtc,
            CreateEntries());
        var creatorB = CreateEntry(
            "creator-b",
            "deck-2",
            "hash-b",
            777,
            "Budget",
            101,
            "uncertain",
            CachedUtc.AddMinutes(3),
            CreateEntries());

        await _store.UpsertAsync(creatorA);
        await _store.UpsertAsync(creatorB);

        var actual = await _store.GetByCreatorAsync("creator-a");

        var entry = Assert.Single(actual);
        Assert.Equal("creator-a", entry.CreatorSlug);
        Assert.Equal("deck-1", entry.DeckId);
    }

    /// <summary>Verifies that deck counts are grouped by creator slug.</summary>
    [Fact]
    public async Task CountByCreatorAsync_ReturnsCountsPerSlug()
    {
        var entry = CreateMembershipEntry("shared") with { CreatorSlug = "creator-a" };
        await _store.UpsertAsync(entry);
        await _store.UpsertAsync(entry with { DeckId = "another" });
        await _store.UpsertAsync(entry with { CreatorSlug = "creator-b" });

        var counts = await _store.CountByCreatorAsync();

        Assert.Equal(2, counts.Count);
        Assert.Equal(2, counts["creator-a"]);
        Assert.Equal(1, counts["creator-b"]);
    }

    /// <summary>Verifies that count results omit the same suppressed slug as deck reads.</summary>
    [Fact]
    public async Task CountByCreatorAsync_ExcludesSuppressedCreator()
    {
        var suppressions = new CreatorSuppressionStore(RelationalDatabaseConnection.FromSqlitePath(_dbPath));
        var store = new CreatorDeckCacheStore(_dbPath, suppressionStore: suppressions);
        var entry = CreateMembershipEntry() with { CreatorSlug = "suppressed" };
        await store.UpsertAsync(entry);
        await store.UpsertAsync(entry with { CreatorSlug = "control" });
        await suppressions.SuppressAsync("suppressed", [], "test", DateTimeOffset.UtcNow, null);

        var counts = await store.CountByCreatorAsync();

        Assert.Empty(await store.GetByCreatorAsync("suppressed"));
        Assert.False(counts.ContainsKey("suppressed"));
        Assert.Equal((await store.GetByCreatorAsync("control")).Count, counts["control"]);
        Assert.Single(counts);
    }

    /// <summary>Verifies that an empty cache has no creator counts.</summary>
    [Fact]
    public async Task CountByCreatorAsync_EmptyStore_ReturnsEmpty()
    {
        Assert.Empty(await _store.CountByCreatorAsync());
    }

    [Fact]
    public async Task GetByCreatorAsync_SuppressedCreator_ReturnsEmptyAndControlRemainsAvailable()
    {
        var connection = RelationalDatabaseConnection.FromSqlitePath(_dbPath);
        var suppressions = new CreatorSuppressionStore(connection);
        var store = new CreatorDeckCacheStore(_dbPath, suppressionStore: suppressions);
        var suppressed = CreateEntry("suppressed", "deck-1", "hash-1", null, null, 100, "measured", CachedUtc, CreateEntries());
        var control = CreateEntry("control", "deck-2", "hash-2", null, null, 100, "measured", CachedUtc, CreateEntries());
        await store.UpsertAsync(suppressed);
        await store.UpsertAsync(control);
        await suppressions.SuppressAsync("suppressed", [], "test", DateTimeOffset.UtcNow, null);

        Assert.Empty(await store.GetByCreatorAsync("suppressed"));
        Assert.Single(await store.GetByCreatorAsync("control"));
    }

    [Fact]
    public async Task DeleteExceptAsync_DeletesUnlistedRowsForOnlySpecifiedCreator()
    {
        await _store.UpsertAsync(CreateEntry("creator-a", "listed", "hash-a", null, null, 100, "measured", CachedUtc, CreateEntries()));
        await _store.UpsertAsync(CreateEntry("creator-a", "stale", "hash-b", null, null, 100, "measured", CachedUtc, CreateEntries()));
        await _store.UpsertAsync(CreateEntry("creator-b", "other", "hash-c", null, null, 100, "measured", CachedUtc, CreateEntries()));

        var deleted = await _store.DeleteExceptAsync("creator-a", ["listed"]);

        Assert.Equal(1, deleted);
        Assert.Equal(["listed"], (await _store.GetByCreatorAsync("creator-a")).Select(entry => entry.DeckId));
        Assert.Equal(["other"], (await _store.GetByCreatorAsync("creator-b")).Select(entry => entry.DeckId));

        deleted = await _store.DeleteExceptAsync("creator-a", []);

        Assert.Equal(1, deleted);
        Assert.Empty(await _store.GetByCreatorAsync("creator-a"));
    }

    [Fact]
    public async Task UpsertForAccountAsync_NewRow_RoundTripsPlatformAndMembership()
    {
        await CreateAccountTableAsync("ALICE");
        var entry = CreateMembershipEntry() with { Platform = "Moxfield" };

        Assert.True(await _store.UpsertForAccountAsync(entry, "Alice"));

        AssertEntriesEqual(entry with { Platform = "moxfield" }, Assert.Single(await _store.GetByCreatorAsync(entry.CreatorSlug)));
        AssertMembership(Assert.Single(await _store.GetMembershipsAsync(entry.CreatorSlug)), "Alice", entry.DeckId);
    }

    [Fact]
    public async Task UpsertForAccountAsync_LegacyNullRow_ReturnsFalseAndLeavesRow()
    {
        var entry = CreateMembershipEntry() with { Platform = null };
        await _store.UpsertAsync(entry);

        Assert.False(await _store.UpsertForAccountAsync(entry with { Platform = "moxfield", ContentHash = "updated" }, "alice"));

        AssertEntriesEqual(entry, Assert.Single(await _store.GetByCreatorAsync(entry.CreatorSlug)));
        Assert.Empty(await _store.GetMembershipsAsync(entry.CreatorSlug));
    }

    [Fact]
    public async Task UpsertForAccountAsync_SameRawIdOtherPlatform_ReturnsFalseAndKeepsRow()
    {
        var entry = CreateMembershipEntry();
        Assert.True(await _store.UpsertForAccountAsync(entry, "alice"));

        Assert.False(await _store.UpsertForAccountAsync(entry with { Platform = "archidekt", ContentHash = "updated" }, "bob"));

        AssertEntriesEqual(entry, Assert.Single(await _store.GetByCreatorAsync(entry.CreatorSlug)));
        AssertMembership(Assert.Single(await _store.GetMembershipsAsync(entry.CreatorSlug)), "alice", entry.DeckId);
    }

    [Fact]
    public async Task UpsertForAccountAsync_AccountRowMissing_ReturnsFalseAndWritesNothing()
    {
        await CreateAccountTableAsync();
        var entry = CreateMembershipEntry();

        Assert.False(await _store.UpsertForAccountAsync(entry, "alice"));

        Assert.Empty(await _store.GetByCreatorAsync(entry.CreatorSlug));
        Assert.Empty(await _store.GetMembershipsAsync(entry.CreatorSlug));
    }

    [Fact]
    public async Task ClaimLegacyRowsAsync_SetsPrimaryPlatformAndMembership()
    {
        var entry = CreateMembershipEntry() with { Platform = null };
        var existing = CreateMembershipEntry("already-attributed") with { Platform = "archidekt" };
        await _store.UpsertAsync(entry);
        Assert.True(await _store.UpsertForAccountAsync(existing, "bob"));
        await CreateAccountTableAsync("ALICE");

        await _store.ClaimLegacyRowsAsync(entry.CreatorSlug, "Moxfield", "alice");

        var rows = await _store.GetByCreatorAsync(entry.CreatorSlug);
        AssertEntriesEqual(entry with { Platform = "moxfield" }, Assert.Single(rows, row => row.DeckId == entry.DeckId));
        AssertEntriesEqual(existing, Assert.Single(rows, row => row.DeckId == existing.DeckId));
        var memberships = await _store.GetMembershipsAsync(entry.CreatorSlug);
        Assert.Equal(2, memberships.Count);
        AssertMembership(Assert.Single(memberships, membership => membership.DeckId == entry.DeckId), "alice", entry.DeckId);
    }

    [Fact]
    public async Task ClaimLegacyRowsAsync_Twice_IsIdempotent()
    {
        var entry = CreateMembershipEntry() with { Platform = null };
        await _store.UpsertAsync(entry);

        await _store.ClaimLegacyRowsAsync(entry.CreatorSlug, "moxfield", "Alice");
        await _store.ClaimLegacyRowsAsync(entry.CreatorSlug, "moxfield", "alice");
        await _store.ClaimLegacyRowsAsync(entry.CreatorSlug, "archidekt", "bob");

        AssertEntriesEqual(entry with { Platform = "moxfield" }, Assert.Single(await _store.GetByCreatorAsync(entry.CreatorSlug)));
        AssertMembership(Assert.Single(await _store.GetMembershipsAsync(entry.CreatorSlug)), "Alice", entry.DeckId);
    }

    [Fact]
    public async Task ClaimLegacyRowsAsync_AccountRowMissing_LeavesRowsUnclaimed()
    {
        var entry = CreateMembershipEntry() with { Platform = null };
        await _store.UpsertAsync(entry);
        await CreateAccountTableAsync();

        await _store.ClaimLegacyRowsAsync(entry.CreatorSlug, "moxfield", "alice");

        AssertEntriesEqual(entry, Assert.Single(await _store.GetByCreatorAsync(entry.CreatorSlug)));
        Assert.Empty(await _store.GetMembershipsAsync(entry.CreatorSlug));
    }

    [Fact]
    public async Task AttributeAsync_SamePlatformRow_AddsMembershipWithoutContentChange()
    {
        var entry = CreateMembershipEntry();
        Assert.True(await _store.UpsertForAccountAsync(entry, "alice"));

        await _store.AttributeAsync(entry.CreatorSlug, "Moxfield", "Bob", [entry.DeckId, "missing"]);
        await _store.AttributeAsync(entry.CreatorSlug, "moxfield", "bob", [entry.DeckId]);

        AssertEntriesEqual(entry, Assert.Single(await _store.GetByCreatorAsync(entry.CreatorSlug)));
        var memberships = await _store.GetMembershipsAsync(entry.CreatorSlug);
        Assert.Equal(2, memberships.Count);
        AssertMembership(Assert.Single(memberships, membership => membership.AccountUsername == "Bob"), "Bob", entry.DeckId);
    }

    [Fact]
    public async Task AttributeAsync_OtherPlatformOrNullRow_AddsNoMembership()
    {
        var entry = CreateMembershipEntry();
        var legacy = CreateMembershipEntry("legacy") with { Platform = null };
        Assert.True(await _store.UpsertForAccountAsync(entry, "alice"));
        await _store.UpsertAsync(legacy);

        await _store.AttributeAsync(entry.CreatorSlug, "archidekt", "bob", [entry.DeckId, legacy.DeckId]);

        AssertMembership(Assert.Single(await _store.GetMembershipsAsync(entry.CreatorSlug)), "alice", entry.DeckId);
        AssertEntriesEqual(legacy, Assert.Single(await _store.GetByCreatorAsync(entry.CreatorSlug), row => row.DeckId == legacy.DeckId));
    }

    [Fact]
    public async Task AttributeAsync_AccountRowMissing_AddsNoMembership()
    {
        var entry = CreateMembershipEntry();
        await CreateAccountTableAsync("alice");
        Assert.True(await _store.UpsertForAccountAsync(entry, "alice"));

        await _store.AttributeAsync(entry.CreatorSlug, "moxfield", "bob", [entry.DeckId]);

        AssertMembership(Assert.Single(await _store.GetMembershipsAsync(entry.CreatorSlug)), "alice", entry.DeckId);
    }

    [Fact]
    public async Task PruneAccountAsync_SharedDeck_KeepsRowWhileOtherMembershipRemains()
    {
        var entry = CreateMembershipEntry();
        Assert.True(await _store.UpsertForAccountAsync(entry, "a"));
        Assert.True(await _store.UpsertForAccountAsync(entry, "b"));

        Assert.Equal(0, await _store.PruneAccountAsync(entry.CreatorSlug, "moxfield", "A", []));

        AssertEntriesEqual(entry, Assert.Single(await _store.GetByCreatorAsync(entry.CreatorSlug)));
        AssertMembership(Assert.Single(await _store.GetMembershipsAsync(entry.CreatorSlug)), "b", entry.DeckId);
    }

    [Fact]
    public async Task PruneAccountAsync_LastMembership_DeletesRow()
    {
        var entry = CreateMembershipEntry();
        Assert.True(await _store.UpsertForAccountAsync(entry, "alice"));

        Assert.Equal(1, await _store.PruneAccountAsync(entry.CreatorSlug, "moxfield", "alice", []));

        Assert.Null(await _store.GetContentHashAsync(entry.CreatorSlug, entry.DeckId));
        Assert.Empty(await _store.GetMembershipsAsync(entry.CreatorSlug));
    }

    [Fact]
    public async Task PruneAccountAsync_LeavesUnclaimedLegacyRows()
    {
        var entry = CreateMembershipEntry() with { Platform = null };
        await _store.UpsertAsync(entry);

        Assert.Equal(0, await _store.PruneAccountAsync(entry.CreatorSlug, "moxfield", "alice", []));

        AssertEntriesEqual(entry, Assert.Single(await _store.GetByCreatorAsync(entry.CreatorSlug)));
    }

    [Fact]
    public async Task GetByCreatorAsync_AfterPruneAccount_OmitsOrphanedRows()
    {
        var keep = CreateMembershipEntry("keep");
        var drop = CreateMembershipEntry("drop");
        Assert.True(await _store.UpsertForAccountAsync(keep, "alice"));
        Assert.True(await _store.UpsertForAccountAsync(drop, "alice"));

        Assert.Equal(1, await _store.PruneAccountAsync(keep.CreatorSlug, "moxfield", "alice", [keep.DeckId]));

        AssertEntriesEqual(keep, Assert.Single(await _store.GetByCreatorAsync(keep.CreatorSlug)));
        AssertMembership(Assert.Single(await _store.GetMembershipsAsync(keep.CreatorSlug)), "alice", keep.DeckId);
    }

    [Fact]
    public async Task DeleteAccountAsync_MembershipTableMissing_PrimaryDeletesLegacyRowsOnly()
    {
        await using var connection = await OpenDatabaseAsync();
        await CreateLegacyCacheTableAsync(connection);
        using var transaction = connection.BeginTransaction();

        await CreatorDeckMembershipCommands.DeleteAccountAsync(connection, transaction, "creator-a", "moxfield", "alice", wasPrimary: false);
        await CreatorDeckMembershipCommands.DeleteAccountAsync(connection, transaction, "creator-b", "moxfield", "bob", wasPrimary: true);
        await transaction.CommitAsync();

        Assert.Equal("creator-a", await ExecuteScalarAsync(connection, "SELECT creator_slug FROM creator_deck_cache;"));
        Assert.Equal(0L, await ExecuteScalarAsync(connection, "SELECT COUNT(*) FROM sqlite_master WHERE name = 'creator_deck_membership';"));
        Assert.Equal(0L, await ExecuteScalarAsync(connection, "SELECT COUNT(*) FROM pragma_table_info('creator_deck_cache') WHERE name = 'platform';"));
    }

    [Fact]
    public async Task DeleteExceptAsync_AlsoDeletesMembershipsOfDeletedRows()
    {
        var keep = CreateMembershipEntry("keep");
        var drop = CreateMembershipEntry("drop");
        Assert.True(await _store.UpsertForAccountAsync(keep, "alice"));
        Assert.True(await _store.UpsertForAccountAsync(drop, "alice"));
        Assert.True(await _store.UpsertForAccountAsync(drop, "bob"));

        Assert.Equal(1, await _store.DeleteExceptAsync(keep.CreatorSlug, [keep.DeckId]));

        AssertMembership(Assert.Single(await _store.GetMembershipsAsync(keep.CreatorSlug)), "alice", keep.DeckId);

        Assert.Equal(1, await _store.DeleteExceptAsync(keep.CreatorSlug, []));
        Assert.Empty(await _store.GetMembershipsAsync(keep.CreatorSlug));
    }

    [Fact]
    public async Task EnsureSchemaAsync_LegacyTable_AddsPlatformColumnAndMembershipTable()
    {
        await using var connection = await OpenDatabaseAsync();
        await CreateLegacyCacheTableAsync(connection);

        await _store.EnsureSchemaAsync();

        Assert.Equal(1L, await ExecuteScalarAsync(connection, "SELECT COUNT(*) FROM pragma_table_info('creator_deck_cache') WHERE name = 'platform' AND type = 'TEXT' AND [notnull] = 0;"));
        Assert.Equal(1L, await ExecuteScalarAsync(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'creator_deck_membership';"));
        Assert.Null(Assert.Single(await _store.GetByCreatorAsync("creator-a")).Platform);
    }

    [Fact]
    public async Task EnsureSchemaAsync_LegacyDb_AddsDeckNameAndCurationTables()
    {
        await using var connection = await OpenDatabaseAsync();
        await CreateLegacyCacheTableAsync(connection);

        await _store.EnsureSchemaAsync();

        Assert.Equal(1L, await ExecuteScalarAsync(connection, """
            SELECT COUNT(*) FROM pragma_table_info('creator_deck_cache')
             WHERE name = 'deck_name' AND type = 'TEXT' AND [notnull] = 0;
            """));
        Assert.Equal(4L, await ExecuteScalarAsync(connection, """
            SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name IN (
                'creator_deck_selection', 'creator_manual_deck', 'creator_skipped_deck', 'creator_deck_metric'
            );
            """));
        Assert.Null(Assert.Single(await _store.GetByCreatorAsync("creator-a")).DeckName);
    }

    [Fact]
    public async Task Upsert_NullDeckName_KeepsStoredName()
    {
        var entry = CreateDeckSet("creator-a")[0] with { DeckName = "Original" };
        await _store.UpsertAsync(entry);

        await _store.UpsertAsync(entry with { DeckName = null, ContentHash = "new hash" });

        var actual = Assert.Single(await _store.GetByCreatorAsync(entry.CreatorSlug));
        Assert.Equal("Original", actual.DeckName);
        Assert.Equal("new hash", actual.ContentHash);
    }

    [Fact]
    public async Task DeleteAccountAsync_Phase1DbWithoutCurationTables_Succeeds()
    {
        await using var connection = await OpenDatabaseAsync();
        await CreateLegacyCacheTableAsync(connection);
        await CreatorDeckCacheStore.TryAddPlatformColumnAsync(connection);
        await ExecuteSqlAsync(connection, """
            CREATE TABLE creator_deck_membership (
                creator_slug TEXT NOT NULL,
                platform TEXT NOT NULL COLLATE NOCASE,
                account_username TEXT NOT NULL COLLATE NOCASE,
                deck_id TEXT NOT NULL,
                PRIMARY KEY (creator_slug, platform, account_username, deck_id)
            );
            UPDATE creator_deck_cache SET platform = 'moxfield' WHERE creator_slug = 'creator-a';
            INSERT INTO creator_deck_membership VALUES ('creator-a', 'moxfield', 'alice', 'd5');
            """);
        var sources = new CreatorProfileSourceStore(_dbPath);
        await sources.UpsertAsync(new CreatorProfileSource
        {
            Slug = "creator-a",
            Platform = "moxfield",
            ProfileUsername = "alice",
            UpdatedUtc = CachedUtc
        });
        await sources.AddAccountAsync(new CreatorProfileAccount
        {
            Slug = "creator-a",
            Platform = "moxfield",
            Username = "bob",
            AddedUtc = CachedUtc
        });

        Assert.True(await sources.RemoveAccountAsync("creator-a", "moxfield", "alice"));

        Assert.Equal("bob", Assert.Single(await sources.ListAccountsAsync("creator-a")).Username);
        Assert.Equal("creator-b", await ExecuteScalarAsync(connection, "SELECT creator_slug FROM creator_deck_cache;"));
        Assert.Equal(0L, await ExecuteScalarAsync(connection, "SELECT COUNT(*) FROM creator_deck_membership;"));
        Assert.Equal(0L, await ExecuteScalarAsync(connection, "SELECT COUNT(*) FROM sqlite_master WHERE name = 'creator_deck_selection';"));
    }

    [Fact]
    public async Task EnsureSchemaAsync_ColumnAddedConcurrently_DoesNotThrow()
    {
        await using var firstConnection = await OpenDatabaseAsync();
        await CreateLegacyCacheTableAsync(firstConnection);
        const string countPlatformColumns = "SELECT COUNT(*) FROM pragma_table_info('creator_deck_cache') WHERE name = 'platform';";
        Assert.Equal(0L, await ExecuteScalarAsync(firstConnection, countPlatformColumns));

        await using var secondConnection = await OpenDatabaseAsync();
        await ExecuteSqlAsync(secondConnection, "ALTER TABLE creator_deck_cache ADD COLUMN platform TEXT NULL;");

        // Why: replay the first connection's ALTER after its stale schema check to exercise the real duplicate-column error.
        await CreatorDeckCacheStore.TryAddPlatformColumnAsync(firstConnection);
        await _store.EnsureSchemaAsync();

        Assert.Equal(1L, await ExecuteScalarAsync(firstConnection, countPlatformColumns));
        Assert.Equal(1L, await ExecuteScalarAsync(firstConnection, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'creator_deck_membership';"));
    }

    private static CreatorDeckCacheEntry CreateMembershipEntry(string deckId = "d5")
        => CreateEntry("creator-a", deckId, "hash", null, null, 100, "measured", CachedUtc, CreateEntries()) with { Platform = "moxfield" };

    private static void AssertMembership(CreatorDeckMembership membership, string accountUsername, string deckId)
    {
        Assert.Equal("moxfield", membership.Platform);
        Assert.Equal(accountUsername, membership.AccountUsername);
        Assert.Equal(deckId, membership.DeckId);
    }

    private async Task<SqliteConnection> OpenDatabaseAsync(CancellationToken cancellationToken = default)
    {
        var connection = new SqliteConnection($"Data Source={Path.GetFullPath(_dbPath)}");
        await connection.OpenAsync(cancellationToken);
        return connection;
    }

    private async Task CreateAccountTableAsync(string? username = null, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenDatabaseAsync(cancellationToken);
        await ExecuteSqlAsync(connection, """
            CREATE TABLE creator_profile_account (
                slug TEXT NOT NULL,
                platform TEXT NOT NULL COLLATE NOCASE,
                username TEXT NOT NULL COLLATE NOCASE,
                PRIMARY KEY (slug, platform, username)
            );
            """, cancellationToken);
        if (username is not null)
        {
            using var command = connection.CreateCommand();
            command.CommandText = "INSERT INTO creator_profile_account VALUES ('creator-a', 'moxfield', @username);";
            command.Parameters.AddWithValue("@username", username);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    private static async Task CreateLegacyCacheTableAsync(SqliteConnection connection, CancellationToken cancellationToken = default)
    {
        await ExecuteSqlAsync(connection, """
            CREATE TABLE creator_deck_cache (
                creator_slug TEXT NOT NULL,
                deck_id TEXT NOT NULL,
                content_hash TEXT NOT NULL,
                folder_id INTEGER NULL,
                folder_name TEXT NULL,
                size INTEGER NOT NULL,
                confidence_marker TEXT NOT NULL,
                entries_json TEXT NOT NULL,
                cached_utc TEXT NOT NULL,
                PRIMARY KEY (creator_slug, deck_id)
            );
            INSERT INTO creator_deck_cache VALUES
                ('creator-a', 'd5', 'hash', NULL, NULL, 100, 'measured', '[]', '2026-07-11T18:05:00Z'),
                ('creator-b', 'd5', 'hash', NULL, NULL, 100, 'measured', '[]', '2026-07-11T18:05:00Z');
            """, cancellationToken);
    }

    private static async Task ExecuteSqlAsync(SqliteConnection connection, string sql, CancellationToken cancellationToken = default)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<object?> ExecuteScalarAsync(SqliteConnection connection, string sql, CancellationToken cancellationToken = default)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync(cancellationToken);
    }

    private static List<CreatorDeckCacheEntry> CreateDeckSet(string creatorSlug)
        =>
        [
            CreateEntry(
                    creatorSlug,
                    "deck-001",
                    "hash-001",
                    10,
                    "Current",
                    100,
                    "measured",
                    CachedUtc,
                    CreateEntries()),
                CreateEntry(
                    creatorSlug,
                    "deck-002",
                    "hash-002",
                    20,
                    "Budget",
                    103,
                    "near-precon",
                    CachedUtc.AddMinutes(7),
                    new[]
                    {
                        new DeckEntry
                        {
                            Name = "Sakura-Tribe Elder",
                            NormalizedName = "sakura-tribe elder",
                            Quantity = 1,
                            Board = "mainboard",
                            SetCode = "ima",
                            CollectorNumber = "185",
                            Category = "Ramp,Creature",
                            IsFoil = false
                        },
                        new DeckEntry
                        {
                            Name = "Command Tower",
                            NormalizedName = "command tower",
                            Quantity = 1,
                            Board = "mainboard",
                            SetCode = "clb",
                            CollectorNumber = "350",
                            Category = "Land",
                            IsFoil = true
                        }
                    })
        ];

    private static IReadOnlyList<DeckEntry> CreateEntries()
        =>
        [
            new DeckEntry
                {
                    Name = "Mystic Remora",
                    NormalizedName = "mystic remora",
                    Quantity = 1,
                    Board = "mainboard",
                    SetCode = "ice",
                    CollectorNumber = "87",
                    Category = "Draw",
                    IsFoil = false
                },
                new DeckEntry
                {
                    Name = "Tymna the Weaver",
                    NormalizedName = "tymna the weaver",
                    Quantity = 1,
                    Board = "commander",
                    SetCode = "c16",
                    CollectorNumber = "45",
                    Category = "Commander,Draw",
                    IsFoil = true
                },
                new DeckEntry
                {
                    Name = "Arid Mesa",
                    NormalizedName = "arid mesa",
                    Quantity = 1,
                    Board = "mainboard",
                    SetCode = "mh2",
                    CollectorNumber = "244",
                    Category = "Land",
                    IsFoil = false
                }
        ];

    private static CreatorDeckCacheEntry CreateEntry(
        string creatorSlug,
        string deckId,
        string contentHash,
        int? folderId,
        string? folderName,
        int size,
        string confidenceMarker,
        DateTimeOffset cachedUtc,
        IReadOnlyList<DeckEntry> entries)
        => new()
        {
            CreatorSlug = creatorSlug,
            DeckId = deckId,
            ContentHash = contentHash,
            FolderId = folderId,
            FolderName = folderName,
            Size = size,
            ConfidenceMarker = confidenceMarker,
            Entries = entries,
            CachedUtc = cachedUtc
        };

    private static void AssertEntriesEqual(CreatorDeckCacheEntry expected, CreatorDeckCacheEntry actual)
    {
        Assert.Equal(expected.CreatorSlug, actual.CreatorSlug);
        Assert.Equal(expected.DeckId, actual.DeckId);
        Assert.Equal(expected.Platform, actual.Platform);
        Assert.Equal(expected.ContentHash, actual.ContentHash);
        Assert.Equal(expected.FolderId, actual.FolderId);
        Assert.Equal(expected.FolderName, actual.FolderName);
        Assert.Equal(expected.Size, actual.Size);
        Assert.Equal(expected.ConfidenceMarker, actual.ConfidenceMarker);
        AssertDeckEntriesEqual(expected.Entries, actual.Entries);
        AssertCloseTo(expected.CachedUtc, actual.CachedUtc);
    }

    private static void AssertDeckEntriesEqual(IReadOnlyList<DeckEntry> expected, IReadOnlyList<DeckEntry> actual)
    {
        Assert.Equal(expected.Count, actual.Count);
        for (var i = 0; i < expected.Count; i++)
        {
            Assert.Equal(expected[i].Name, actual[i].Name);
            Assert.Equal(expected[i].NormalizedName, actual[i].NormalizedName);
            Assert.Equal(expected[i].Quantity, actual[i].Quantity);
            Assert.Equal(expected[i].Board, actual[i].Board);
            Assert.Equal(expected[i].SetCode, actual[i].SetCode);
            Assert.Equal(expected[i].CollectorNumber, actual[i].CollectorNumber);
            Assert.Equal(expected[i].Category, actual[i].Category);
            Assert.Equal(expected[i].IsFoil, actual[i].IsFoil);
        }
    }

    private static void AssertCloseTo(DateTimeOffset expected, DateTimeOffset actual)
    {
        var delta = (expected - actual).Duration();
        Assert.True(
            delta <= TimeSpan.FromSeconds(1),
            $"Expected timestamp within 1 second. Expected {expected:o}, actual {actual:o}.");
    }
}
