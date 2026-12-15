using System.IO;
using DeckFlow.Core.Content;
using Microsoft.Data.Sqlite;

namespace DeckFlow.Core.Tests;

public sealed class CreatorProfileSourceStoreTests : IDisposable
{
    private static void ClearPool(string path) => SqliteConnection.ClearPool(new SqliteConnection($"Data Source={Path.GetFullPath(path)}"));
    private static readonly DateTimeOffset SourceUpdatedUtc = DateTimeOffset.Parse("2026-07-11T15:22:33Z");
    private readonly string _dbPath;
    private readonly CreatorProfileSourceStore _store;

    public CreatorProfileSourceStoreTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"creator-profile-source-test-{Guid.NewGuid():N}.db");
        _store = new CreatorProfileSourceStore(_dbPath);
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

    [Fact]
    public async Task UpsertAsync_ThenGetBySlug_RoundTripsFullShape()
    {
        var expected = CreateCuratedSource("full-round-trip");

        await _store.UpsertAsync(expected);

        var actual = await _store.GetBySlugAsync(expected.Slug);

        Assert.NotNull(actual);
        AssertSourcesEqual(expected, actual!);
    }

    [Fact]
    public async Task UpsertAsync_UncuratedDefault_RoundTripsNullFreshnessAndEmptyWeights()
    {
        var expected = CreateCuratedSource("uncurated-default") with
        {
            FolderWeights = new Dictionary<int, double>(),
            WeightsUncurated = true,
            LastCrawledUtc = null
        };

        await _store.UpsertAsync(expected);

        var actual = await _store.GetBySlugAsync(expected.Slug);

        Assert.NotNull(actual);
        Assert.True(actual!.WeightsUncurated);
        Assert.Empty(actual.FolderWeights);
        Assert.Null(actual.LastCrawledUtc);
        Assert.Equal(expected.ProfileUsername, actual.ProfileUsername);
    }

    [Fact]
    public async Task UpsertAsync_ReupsertSameSlug_OverwritesFolderWeights()
    {
        var original = CreateCuratedSource("overwrite-same-slug");
        var updated = original with
        {
            FolderWeights = new Dictionary<int, double>
            {
                [9001] = 0.25,
                [9002] = 1.0
            },
            UpdatedUtc = original.UpdatedUtc.AddMinutes(7)
        };

        await _store.UpsertAsync(original);
        await _store.UpsertAsync(updated);

        var actual = await _store.GetBySlugAsync(original.Slug);

        Assert.NotNull(actual);
        AssertFolderWeightsEqual(updated.FolderWeights, actual!.FolderWeights);
        AssertCloseTo(updated.UpdatedUtc, actual.UpdatedUtc);
    }

    [Fact]
    public async Task SetLastCrawledAsync_UpdatesFreshnessWithoutChangingWeights()
    {
        var expected = CreateCuratedSource("set-last-crawled") with
        {
            LastCrawledUtc = null
        };
        var refreshedUtc = expected.UpdatedUtc.AddHours(6);

        await _store.UpsertAsync(expected);
        await _store.SetLastCrawledAsync(expected.Slug, refreshedUtc);

        var actual = await _store.GetBySlugAsync(expected.Slug);

        Assert.NotNull(actual);
        AssertFolderWeightsEqual(expected.FolderWeights, actual!.FolderWeights);
        AssertCloseTo(refreshedUtc, Assert.IsType<DateTimeOffset>(actual.LastCrawledUtc));
        Assert.Equal(expected.WeightsUncurated, actual.WeightsUncurated);
    }

    /// <summary>Verifies that listing materializes a legacy primary only once.</summary>
    [Fact]
    public async Task ListAccountsAsync_SourceWithoutAccountRows_InsertsPrimaryOnce()
    {
        await InsertLegacySourceAsync();

        var primary = Assert.Single(await _store.ListAccountsAsync("builder"));

        Assert.True(primary.IsPrimary);
        Assert.Equal("Alice", primary.Username);
        Assert.Equal(SourceUpdatedUtc, primary.LastCrawledUtc);
        Assert.Equal(SourceUpdatedUtc, primary.AddedUtc);
        Assert.Equal(primary, Assert.Single(await _store.ListAccountsAsync("builder")));
    }

    /// <summary>Verifies that a mixed-case source platform produces one canonical primary account.</summary>
    [Fact]
    public async Task ListAccountsAsync_SourcePlatformMixedCase_InsertsLowercasePrimaryOnce()
    {
        await InsertLegacySourceAsync(platform: "Moxfield");

        var primary = Assert.Single(await _store.ListAccountsAsync("builder"));

        Assert.True(primary.IsPrimary);
        Assert.Equal("moxfield", primary.Platform);
        Assert.Equal(primary, Assert.Single(await _store.ListAccountsAsync("builder")));
    }

    /// <summary>Verifies that an unsupported legacy platform still materializes as an account.</summary>
    [Fact]
    public async Task ListAccountsAsync_UnsupportedLegacyPlatform_MaterializesAsIs()
    {
        await InsertLegacySourceAsync(platform: "deckstats");

        var primary = Assert.Single(await _store.ListAccountsAsync("builder"));

        Assert.True(primary.IsPrimary);
        Assert.Equal("deckstats", primary.Platform);
    }

    /// <summary>Verifies that adding a secondary before the first read materializes the primary.</summary>
    [Fact]
    public async Task AddAccountAsync_LegacySourceBeforeFirstList_KeepsPrimary()
    {
        await InsertLegacySourceAsync();
        await _store.AddAccountAsync(CreateAccount());

        Assert.Collection(await _store.ListAccountsAsync("builder"),
            primary => Assert.True(primary.IsPrimary),
            secondary => Assert.Equal("Bob", secondary.Username));
    }

    /// <summary>Verifies that the primary precedes a secondary even when it was added later.</summary>
    [Fact]
    public async Task AddAccountAsync_SecondAccount_ListsPrimaryFirst()
    {
        var source = await SavePrimaryAsync();
        var secondary = CreateAccount() with { AddedUtc = SourceUpdatedUtc.AddDays(-1) };
        await _store.AddAccountAsync(secondary);

        Assert.Collection(await _store.ListAccountsAsync(source.Slug),
            primary => Assert.True(primary.IsPrimary),
            account => Assert.Equal(secondary, account));
    }

    /// <summary>Verifies that ASCII username case does not distinguish duplicate accounts.</summary>
    [Fact]
    public async Task AddAccountAsync_DuplicateDifferentCase_Throws()
    {
        await SavePrimaryAsync();
        await _store.AddAccountAsync(CreateAccount());

        var exception = await Assert.ThrowsAsync<AccountAlreadyExistsException>(
            () => _store.AddAccountAsync(CreateAccount("bOB")));

        Assert.Equal("Account already on this builder.", exception.Message);
    }

    /// <summary>Verifies that platform case does not distinguish duplicate accounts.</summary>
    [Fact]
    public async Task AddAccountAsync_PlatformCaseVariantOfPrimary_Throws()
    {
        await SavePrimaryAsync();

        var exception = await Assert.ThrowsAsync<AccountAlreadyExistsException>(
            () => _store.AddAccountAsync(CreateAccount("Alice") with { Platform = "Moxfield" }));

        Assert.Equal("Account already on this builder.", exception.Message);
    }

    /// <summary>Verifies that non-ASCII case variants can be stored as separate accounts.</summary>
    [Fact]
    public async Task AddAccountAsync_NonAsciiCaseVariant_IsDistinct()
    {
        await SavePrimaryAsync();
        await _store.AddAccountAsync(CreateAccount("Élodie"));
        await _store.AddAccountAsync(CreateAccount("élodie"));

        var accounts = await _store.ListAccountsAsync("builder");

        Assert.Collection(accounts,
            primary => Assert.Equal("Alice", primary.Username),
            secondary => Assert.Equal("Élodie", secondary.Username),
            secondary => Assert.Equal("élodie", secondary.Username));
    }

    /// <summary>Verifies that a case-only edit changes the stored spelling and preserves history.</summary>
    [Fact]
    public async Task UpsertAsync_AsciiCaseOnlyChange_UpdatesAccountUsernameCasing()
    {
        var source = await SavePrimaryAsync();

        await _store.UpsertAsync(source with { ProfileUsername = "aLICE" });

        var primary = Assert.Single(await _store.ListAccountsAsync(source.Slug));
        Assert.True(primary.IsPrimary);
        Assert.Equal("aLICE", primary.Username);
        Assert.Equal(source.LastCrawledUtc, primary.LastCrawledUtc);
        Assert.Equal(source.UpdatedUtc, primary.AddedUtc);
    }

    /// <summary>Verifies that replacing the primary clears its stamps and removes its decks.</summary>
    [Fact]
    public async Task ReplacePrimaryAccountAsync_NewIdentity_ReplacesRowAndClearsStamps()
    {
        await SavePrimaryAsync();
        var cache = new CreatorDeckCacheStore(_dbPath);
        Assert.True(await cache.UpsertForAccountAsync(CreateCacheEntry("old-deck"), "Alice"));

        await _store.ReplacePrimaryAccountAsync("builder", "Archidekt", "Corrected", "https://example.com/corrected");

        var primary = Assert.Single(await _store.ListAccountsAsync("builder"));
        Assert.True(primary.IsPrimary);
        Assert.Equal("archidekt", primary.Platform);
        Assert.Equal("Corrected", primary.Username);
        Assert.Equal("https://example.com/corrected", primary.ProfileUrl);
        Assert.Null(primary.LastCrawledUtc);
        var source = Assert.IsType<CreatorProfileSource>(await _store.GetBySlugAsync("builder"));
        Assert.Equal(primary.Platform, source.Platform);
        Assert.Equal(primary.Username, source.ProfileUsername);
        Assert.Equal(primary.ProfileUrl, source.ProfileUrl);
        Assert.Null(source.LastCrawledUtc);
        Assert.Empty(await cache.GetByCreatorAsync("builder"));
        Assert.Empty(await cache.GetMembershipsAsync("builder"));
    }

    /// <summary>Verifies that replacing the primary with a secondary clears the promoted account's stamp.</summary>
    [Fact]
    public async Task ReplacePrimaryAccountAsync_ExistingSecondary_PromotesAndClearsItsStamp()
    {
        await SavePrimaryAsync();
        var secondary = CreateAccount() with
        {
            LastCrawledUtc = SourceUpdatedUtc.AddHours(1),
            ProfileUrl = "https://example.com/old"
        };
        await _store.AddAccountAsync(secondary);

        await _store.ReplacePrimaryAccountAsync("builder", "moxfield", "bOB", "https://example.com/new");

        var primary = Assert.Single(await _store.ListAccountsAsync("builder"));
        Assert.Equal(secondary with
        {
            Username = "bOB",
            ProfileUrl = "https://example.com/new",
            LastCrawledUtc = null,
            IsPrimary = true
        }, primary);
        var source = Assert.IsType<CreatorProfileSource>(await _store.GetBySlugAsync("builder"));
        Assert.Equal(primary.Username, source.ProfileUsername);
        Assert.Equal(primary.ProfileUrl, source.ProfileUrl);
        Assert.Null(source.LastCrawledUtc);
    }

    /// <summary>Verifies that replacing the primary preserves decks attributed to a surviving secondary.</summary>
    [Fact]
    public async Task ReplacePrimaryAccountAsync_SharedDeck_KeptForSurvivingSecondary()
    {
        await SavePrimaryAsync();
        await _store.AddAccountAsync(CreateAccount());
        var cache = await SaveSharedCacheAsync();

        await _store.ReplacePrimaryAccountAsync("builder", "moxfield", "Corrected", null);

        await AssertOnlySurvivorDeckAsync(cache);
    }

    /// <summary>Verifies that removing the last account is refused.</summary>
    [Fact]
    public async Task RemoveAccountAsync_LastAccount_Throws()
    {
        await SavePrimaryAsync();

        var exception = await Assert.ThrowsAsync<LastAccountException>(
            () => _store.RemoveAccountAsync("builder", "moxfield", "Alice"));

        Assert.Equal("A deck builder needs at least one account.", exception.Message);
        Assert.Equal("Alice", Assert.Single(await _store.ListAccountsAsync("builder")).Username);
    }

    /// <summary>Verifies that removing the primary promotes the earliest remaining account.</summary>
    [Fact]
    public async Task RemoveAccountAsync_Primary_PromotesRemaining()
    {
        var original = await SavePrimaryAsync();
        var earliest = CreateAccount() with
        {
            Platform = "archidekt",
            ProfileUrl = "https://example.com/bob",
            LastCrawledUtc = SourceUpdatedUtc.AddHours(1)
        };
        await _store.AddAccountAsync(CreateAccount("Carol") with { AddedUtc = earliest.AddedUtc.AddDays(1) });
        await _store.AddAccountAsync(earliest);

        Assert.True(await _store.RemoveAccountAsync("builder", "MOXFIELD", "aLICE"));
        Assert.False(await _store.RemoveAccountAsync("builder", "MOXFIELD", "aLICE"));

        var source = Assert.IsType<CreatorProfileSource>(await _store.GetBySlugAsync("builder"));
        Assert.Equal(earliest.Platform, source.Platform);
        Assert.Equal(earliest.Username, source.ProfileUsername);
        Assert.Equal(earliest.ProfileUrl, source.ProfileUrl);
        Assert.Equal(original.LastCrawledUtc, source.LastCrawledUtc);
        Assert.Collection(await _store.ListAccountsAsync("builder"),
            primary => Assert.Equal(earliest with { IsPrimary = true }, primary),
            secondary => Assert.Equal("Carol", secondary.Username));
    }

    /// <summary>Verifies that reopening the store does not recreate a removed primary.</summary>
    [Fact]
    public async Task RemoveAccountAsync_ThenRestartStore_DoesNotRecreate()
    {
        await SavePrimaryAsync();
        await _store.AddAccountAsync(CreateAccount());
        await _store.RemoveAccountAsync("builder", "moxfield", "Alice");

        var restarted = new CreatorProfileSourceStore(_dbPath);
        var primary = Assert.Single(await restarted.ListAccountsAsync("builder"));

        Assert.True(primary.IsPrimary);
        Assert.Equal("Bob", primary.Username);
    }

    /// <summary>Verifies that a warm survivor's shared deck and membership survive removal.</summary>
    [Fact]
    public async Task RemoveAccountAsync_WarmSurvivorListsSharedDeck_KeepsSharedRow()
    {
        await SavePrimaryAsync();
        var stamp = SourceUpdatedUtc.AddHours(1);
        await _store.AddAccountAsync(CreateAccount() with { LastCrawledUtc = stamp });
        var cache = await SaveSharedCacheAsync();

        await _store.RemoveAccountAsync("builder", "moxfield", "Alice");

        await AssertOnlySurvivorDeckAsync(cache);
        Assert.Equal(stamp, Assert.Single(await _store.ListAccountsAsync("builder")).LastCrawledUtc);
    }

    /// <summary>Verifies that removing the primary deletes its unclaimed legacy decks.</summary>
    [Fact]
    public async Task RemoveAccountAsync_Primary_DeletesUnclaimedLegacyRows()
    {
        await SavePrimaryAsync();
        await _store.AddAccountAsync(CreateAccount());
        var cache = new CreatorDeckCacheStore(_dbPath);
        await cache.UpsertAsync(CreateCacheEntry("legacy") with { Platform = null });

        await _store.RemoveAccountAsync("builder", "moxfield", "Alice");

        Assert.Empty(await cache.GetByCreatorAsync("builder"));
        Assert.Empty(await cache.GetMembershipsAsync("builder"));
    }

    /// <summary>Verifies that a legacy deck attributed to a survivor is preserved.</summary>
    [Fact]
    public async Task RemoveAccountAsync_Primary_KeepsClaimedRowListedBySurvivor()
    {
        await InsertLegacySourceAsync();
        await _store.AddAccountAsync(CreateAccount());
        var cache = new CreatorDeckCacheStore(_dbPath);
        await cache.UpsertAsync(CreateCacheEntry("shared") with { Platform = null });
        await cache.ClaimLegacyRowsAsync("builder", "moxfield", "Alice");
        Assert.Equal("Alice", Assert.Single(await cache.GetMembershipsAsync("builder")).AccountUsername);
        await cache.AttributeAsync("builder", "moxfield", "Bob", ["shared"]);

        await _store.RemoveAccountAsync("builder", "moxfield", "Alice");

        await AssertOnlySurvivorDeckAsync(cache);
    }

    /// <summary>Verifies that a cleanup failure rolls back the source, account, and cache changes.</summary>
    [Fact]
    public async Task RemoveAccountAsync_CleanupFails_AccountRowSurvives()
    {
        var originalSource = await SavePrimaryAsync();
        await _store.AddAccountAsync(CreateAccount());
        var originalAccounts = await _store.ListAccountsAsync("builder");
        var cache = await SaveSharedCacheAsync();
        var originalDecks = await cache.GetByCreatorAsync("builder");
        var originalMemberships = await cache.GetMembershipsAsync("builder");
        var store = new CreatorProfileSourceStore(_dbPath, async cancellationToken =>
        {
            var connection = new SqliteConnection($"Data Source={_dbPath};Pooling=False");
            await connection.OpenAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            // Why: A connection-local trigger fails the real membership DELETE inside the transaction.
            command.CommandText = """
                CREATE TEMP TRIGGER fail_membership_delete BEFORE DELETE ON creator_deck_membership
                BEGIN
                    SELECT RAISE(ABORT, 'membership cleanup failed');
                END;
                """;
            await command.ExecuteNonQueryAsync(cancellationToken);
            return connection;
        });

        var exception = await Assert.ThrowsAsync<SqliteException>(
            () => store.RemoveAccountAsync("builder", "moxfield", "Alice"));

        Assert.Contains("membership cleanup failed", exception.Message);
        // Why: Check stored rows before a list can materialize a missing primary.
        Assert.Equal(2L, Assert.IsType<long>(await ExecuteScalarAsync("SELECT COUNT(*) FROM creator_profile_account;")));
        AssertSourcesEqual(originalSource, Assert.IsType<CreatorProfileSource>(await _store.GetBySlugAsync("builder")));
        Assert.Equal(originalAccounts.ToArray(), (await _store.ListAccountsAsync("builder")).ToArray());
        Assert.Equal(originalDecks.Select(deck => deck.DeckId), (await cache.GetByCreatorAsync("builder")).Select(deck => deck.DeckId));
        Assert.Equal(originalMemberships.ToArray(), (await cache.GetMembershipsAsync("builder")).ToArray());
    }

    /// <summary>Verifies that removal succeeds without creating cache tables.</summary>
    [Fact]
    public async Task RemoveAccountAsync_CacheSchemaAbsent_Succeeds()
    {
        await SavePrimaryAsync();
        await _store.AddAccountAsync(CreateAccount());

        await _store.RemoveAccountAsync("builder", "moxfield", "Alice");

        Assert.Equal("Bob", Assert.Single(await _store.ListAccountsAsync("builder")).Username);
        var cacheTables = await ExecuteScalarAsync("""
            SELECT COUNT(*) FROM sqlite_master
            WHERE name IN ('creator_deck_cache', 'creator_deck_membership');
            """);
        Assert.Equal(0L, Assert.IsType<long>(cacheTables));
    }

    /// <summary>Verifies that stamping an account leaves other crawl stamps in place.</summary>
    [Fact]
    public async Task SetAccountLastCrawledAsync_StampsOnlyThatAccount()
    {
        var source = await SavePrimaryAsync();
        await _store.AddAccountAsync(CreateAccount());
        var stamp = SourceUpdatedUtc.AddHours(2);

        await _store.SetAccountLastCrawledAsync("builder", "MOXFIELD", "bOB", stamp);

        Assert.Collection(await _store.ListAccountsAsync("builder"),
            primary => Assert.Equal(source.LastCrawledUtc, primary.LastCrawledUtc),
            secondary => Assert.Equal(stamp, secondary.LastCrawledUtc));
        Assert.Equal(source.LastCrawledUtc, (await _store.GetBySlugAsync("builder"))!.LastCrawledUtc);
    }

    /// <summary>Verifies that clearing account stamps first materializes an existing legacy primary.</summary>
    [Fact]
    public async Task ClearAccountsLastCrawledAsync_LegacySource_ClearsMaterializedPrimary()
    {
        await InsertLegacySourceAsync();

        await _store.ClearAccountsLastCrawledAsync("builder");

        Assert.Null(Assert.Single(await _store.ListAccountsAsync("builder")).LastCrawledUtc);
        Assert.Equal(SourceUpdatedUtc, (await _store.GetBySlugAsync("builder"))!.LastCrawledUtc);
    }

    /// <summary>Verifies that setting and clearing a display name round-trip through the store.</summary>
    [Fact]
    public async Task UpsertAsync_DisplayName_RoundTrips()
    {
        var source = CreateCuratedSource("builder") with { DisplayName = "Alice's Decks" };

        await _store.UpsertAsync(source);

        Assert.Equal(source.DisplayName, (await _store.GetBySlugAsync(source.Slug))!.DisplayName);

        await _store.UpsertAsync(source with { DisplayName = null });

        Assert.Null((await _store.GetBySlugAsync(source.Slug))!.DisplayName);
    }

    /// <summary>Verifies that schema setup adds the display name to a legacy database.</summary>
    [Fact]
    public async Task EnsureSchemaAsync_LegacyTable_AddsDisplayNameColumn()
    {
        await ExecuteScalarAsync("""
            CREATE TABLE creator_profile_source (
                slug TEXT PRIMARY KEY,
                platform TEXT NOT NULL,
                profile_username TEXT NOT NULL,
                profile_url TEXT NULL,
                folder_weights_json TEXT NULL,
                weights_uncurated INTEGER NOT NULL DEFAULT 0,
                last_crawled_utc TEXT NULL,
                updated_utc TEXT NOT NULL DEFAULT (datetime('now'))
            );
            INSERT INTO creator_profile_source (slug, platform, profile_username)
            VALUES ('builder', 'moxfield', 'Alice');
            """);

        await _store.EnsureSchemaAsync();

        var legacy = Assert.IsType<CreatorProfileSource>(await _store.GetBySlugAsync("builder"));
        Assert.Equal("Alice", legacy.ProfileUsername);
        Assert.Null(legacy.DisplayName);
        await _store.UpsertAsync(legacy with { DisplayName = "Alice" });
        Assert.Equal("Alice", (await _store.GetBySlugAsync("builder"))!.DisplayName);
    }

    /// <summary>Verifies that builder summaries include the display name, accounts, and latest crawl.</summary>
    [Fact]
    public async Task ListBuildersAsync_ReturnsAccountsDisplayNameAndMaxStamp()
    {
        await InsertLegacySourceAsync(slug: "z-legacy", displayName: "Legacy");
        var source = await SavePrimaryAsync();
        await _store.UpsertAsync(source with { DisplayName = "Alice's Decks" });
        var stamp = SourceUpdatedUtc.AddHours(3);
        await _store.AddAccountAsync(CreateAccount() with { LastCrawledUtc = stamp });

        var builders = await _store.ListBuildersAsync();

        Assert.Collection(builders,
            builder =>
            {
                Assert.Equal("builder", builder.Slug);
                Assert.Equal("Alice's Decks", builder.DisplayName);
                Assert.Equal(stamp, builder.LastCrawledUtc);
                Assert.Equal(source.UpdatedUtc, builder.UpdatedUtc);
                Assert.Collection(builder.Accounts,
                    primary => Assert.True(primary.IsPrimary),
                    secondary => Assert.Equal("Bob", secondary.Username));
            },
            builder =>
            {
                Assert.Equal("z-legacy", builder.Slug);
                Assert.Equal("Legacy", builder.DisplayName);
                Assert.Equal(SourceUpdatedUtc, builder.LastCrawledUtc);
                Assert.True(Assert.Single(builder.Accounts).IsPrimary);
            });
    }

    private async Task<CreatorProfileSource> SavePrimaryAsync()
    {
        var source = CreateCuratedSource("builder") with
        {
            Platform = "moxfield",
            ProfileUsername = "Alice",
            ProfileUrl = "https://example.com/alice",
            LastCrawledUtc = SourceUpdatedUtc
        };
        await _store.UpsertAsync(source);
        return source;
    }

    private async Task InsertLegacySourceAsync(string platform = "moxfield", string slug = "builder", string? displayName = null)
    {
        await _store.EnsureSchemaAsync();
        // Why: The public upsert materializes an account, so seed a source-only row directly.
        await using var connection = new SqliteConnection($"Data Source={_dbPath}");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO creator_profile_source
                (slug, platform, profile_username, last_crawled_utc, updated_utc, display_name)
            VALUES ($slug, $platform, 'Alice', $stamp, $stamp, $displayName);
            """;
        command.Parameters.AddWithValue("$slug", slug);
        command.Parameters.AddWithValue("$platform", platform);
        command.Parameters.AddWithValue("$stamp", SourceUpdatedUtc.ToString("O"));
        command.Parameters.AddWithValue("$displayName", (object?)displayName ?? DBNull.Value);
        await command.ExecuteNonQueryAsync();
    }

    private async Task<object?> ExecuteScalarAsync(string sql)
    {
        await using var connection = new SqliteConnection($"Data Source={_dbPath}");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync();
    }

    private static CreatorProfileAccount CreateAccount(string username = "Bob")
        => new()
        {
            Slug = "builder",
            Platform = "moxfield",
            Username = username,
            AddedUtc = SourceUpdatedUtc.AddMinutes(1)
        };

    private static CreatorDeckCacheEntry CreateCacheEntry(string deckId)
        => new()
        {
            CreatorSlug = "builder",
            DeckId = deckId,
            Platform = "moxfield",
            ContentHash = "hash",
            Size = 0,
            ConfidenceMarker = "test",
            Entries = [],
            CachedUtc = SourceUpdatedUtc
        };

    private async Task<CreatorDeckCacheStore> SaveSharedCacheAsync()
    {
        var cache = new CreatorDeckCacheStore(_dbPath);
        Assert.True(await cache.UpsertForAccountAsync(CreateCacheEntry("shared"), "Alice"));
        Assert.True(await cache.UpsertForAccountAsync(CreateCacheEntry("shared"), "Bob"));
        Assert.True(await cache.UpsertForAccountAsync(CreateCacheEntry("old-only"), "Alice"));
        return cache;
    }

    private static async Task AssertOnlySurvivorDeckAsync(CreatorDeckCacheStore cache)
    {
        Assert.Equal("shared", Assert.Single(await cache.GetByCreatorAsync("builder")).DeckId);
        var membership = Assert.Single(await cache.GetMembershipsAsync("builder"));
        Assert.Equal("shared", membership.DeckId);
        Assert.Equal("Bob", membership.AccountUsername);
    }

    private static CreatorProfileSource CreateCuratedSource(string slug)
        => new()
        {
            Slug = slug,
            Platform = "archidekt",
            ProfileUsername = "examplecreator",
            ProfileUrl = "https://archidekt.com/u/examplecreator",
            FolderWeights = new Dictionary<int, double>
            {
                [101] = 1.0,
                [202] = 0.5,
                [303] = 0.25
            },
            WeightsUncurated = false,
            LastCrawledUtc = DateTimeOffset.Parse("2026-07-11T14:00:00Z"),
            UpdatedUtc = SourceUpdatedUtc
        };

    private static void AssertSourcesEqual(CreatorProfileSource expected, CreatorProfileSource actual)
    {
        Assert.Equal(expected.Slug, actual.Slug);
        Assert.Equal(expected.Platform, actual.Platform);
        Assert.Equal(expected.ProfileUsername, actual.ProfileUsername);
        Assert.Equal(expected.ProfileUrl, actual.ProfileUrl);
        AssertFolderWeightsEqual(expected.FolderWeights, actual.FolderWeights);
        Assert.Equal(expected.WeightsUncurated, actual.WeightsUncurated);
        AssertCloseTo(
            Assert.IsType<DateTimeOffset>(expected.LastCrawledUtc),
            Assert.IsType<DateTimeOffset>(actual.LastCrawledUtc));
        AssertCloseTo(expected.UpdatedUtc, actual.UpdatedUtc);
    }

    private static void AssertFolderWeightsEqual(
        IReadOnlyDictionary<int, double> expected,
        IReadOnlyDictionary<int, double> actual)
    {
        Assert.Equal(expected.Count, actual.Count);
        foreach (var pair in expected)
        {
            Assert.True(actual.TryGetValue(pair.Key, out var actualWeight));
            Assert.Equal(pair.Value, actualWeight);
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
