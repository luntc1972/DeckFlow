using System.Net;
using DeckFlow.Core.Content;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Knowledge.MeasuredStyleExtraction;
using DeckFlow.Core.Models;
using DeckFlow.Core.Storage;
using DeckFlow.Studio.Models;
using DeckFlow.Studio.ViewModels;
using DeckFlow.Studio.Services.CreatorStyle;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.Scryfall;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RestSharp;
using Xunit;

namespace DeckFlow.Studio.Tests.ViewModels;

/// <summary>
/// Tests for <see cref="CreatorProfileCoordinator"/> covering form rendering, validation,
/// crawl/build orchestration, and action-boundary error handling (PTOOL-04).
/// </summary>
public sealed class CreatorProfileCoordinatorTests
{
    [Fact]
    public void Index_RendersEmptyForm()
    {
        var controller = Build();

        var result = new CreatorProfileViewModel();

        var model = Assert.IsType<CreatorProfileViewModel>(result);
        Assert.Equal("archidekt", model.Platform);
        Assert.Null(model.Profile);
        Assert.Null(model.Report);
        Assert.Null(model.ErrorMessage);
    }

    [Fact]
    public async Task Run_BlankSlug_AddsModelError_AndSkipsPipeline()
    {
        var store = new FakeCreatorProfileSourceStore();
        var calls = new List<string>();
        var controller = Build(store, buildDetailedAsync: (slug, platform, ct) =>
        {
            calls.Add("build");
            return Task.FromResult(NewBuildResult(slug, platform));
        });

        var result = await controller.RunAsync(new CreatorProfileInputModel
        {
            Slug = "   ",
            Username = "user",
            Platform = "archidekt",
        });

        Assert.IsType<CreatorProfileViewModel>(result);
        Assert.NotEmpty(result.ValidationErrors);
        Assert.Contains(result.ValidationErrors[nameof(CreatorProfileInputModel.Slug)], e => !string.IsNullOrEmpty(e));
        Assert.Empty(store.Upserts);
        Assert.Empty(calls);
    }

    [Fact]
    public async Task Run_BlankUsername_AddsModelError_AndSkipsPipeline()
    {
        var store = new FakeCreatorProfileSourceStore();
        var calls = new List<string>();
        var controller = Build(store, buildDetailedAsync: (slug, platform, ct) =>
        {
            calls.Add("build");
            return Task.FromResult(NewBuildResult(slug, platform));
        });

        var result = await controller.RunAsync(new CreatorProfileInputModel
        {
            Slug = "slug",
            Username = "   ",
            Platform = "archidekt",
        });

        Assert.IsType<CreatorProfileViewModel>(result);
        Assert.NotEmpty(result.ValidationErrors);
        Assert.Contains(result.ValidationErrors[nameof(CreatorProfileInputModel.Username)], e => !string.IsNullOrEmpty(e));
        Assert.Empty(store.Upserts);
        Assert.Empty(calls);
    }

    [Fact]
    public async Task Run_InvalidPlatform_AddsModelError_AndSkipsPipeline()
    {
        var store = new FakeCreatorProfileSourceStore();
        var calls = new List<string>();
        var controller = Build(store, buildDetailedAsync: (slug, platform, ct) =>
        {
            calls.Add("build");
            return Task.FromResult(NewBuildResult(slug, platform));
        });

        var result = await controller.RunAsync(new CreatorProfileInputModel
        {
            Slug = "slug",
            Username = "user",
            Platform = "tappedout",
        });

        var model = Assert.IsType<CreatorProfileViewModel>(result);
        Assert.NotEmpty(result.ValidationErrors);
        Assert.Contains(result.ValidationErrors[nameof(CreatorProfileInputModel.Platform)], e => e.Contains("archidekt|moxfield", StringComparison.Ordinal));
        Assert.Empty(store.Upserts);
        Assert.Empty(calls);
        Assert.Equal("tappedout", model.Platform);
    }

    [Fact]
    public async Task Run_InjectedTimeProvider_StampsUpdatedUtc()
    {
        var now = new DateTimeOffset(2030, 4, 5, 6, 7, 8, TimeSpan.Zero);
        var store = new FakeCreatorProfileSourceStore();
        var coordinator = Build(store, timeProvider: new FakeSuppressionTimeProvider(now));

        await coordinator.RunAsync(new CreatorProfileInputModel
        {
            Slug = "creator",
            Username = "CreatorUser",
            Platform = "moxfield",
        });

        Assert.Equal(now, Assert.Single(store.Upserts).UpdatedUtc);
    }

    [Fact]
    public async Task Run_HappyPath_UpsertsCarriesForwardWeightsBuildsAndReports()
    {
        var existing = new CreatorProfileSource
        {
            Slug = "new-slug",
            Platform = "moxfield",
            ProfileUsername = "CreatorUser",
            ProfileUrl = "https://moxfield.example/creatoruser",
            FolderWeights = new Dictionary<int, double> { [7] = 0.5 },
            WeightsUncurated = false,
            LastCrawledUtc = new DateTimeOffset(2026, 9, 1, 12, 0, 0, TimeSpan.Zero),
            UpdatedUtc = new DateTimeOffset(2026, 9, 1, 12, 0, 0, TimeSpan.Zero),
        };
        var store = new FakeCreatorProfileSourceStore(existing);
        var callOrder = new List<string>();
        var profile = NewProfile("new-slug", "moxfield");
        var controller = Build(
            store,
            buildDetailedAsync: (slug, platform, ct) =>
            {
                callOrder.Add("build");
                return Task.FromResult(NewBuildResult(slug, platform, profile));
            },
            timeProvider: new FakeSuppressionTimeProvider(new DateTimeOffset(2026, 9, 9, 12, 0, 0, TimeSpan.Zero)));

        var result = await controller.RunAsync(new CreatorProfileInputModel
        {
            Slug = "  New-Slug  ",
            Username = "CreatorUser",
            Platform = "moxfield",
        });

        var model = Assert.IsType<CreatorProfileViewModel>(result);

        Assert.Single(store.Upserts);
        Assert.Equal("new-slug", store.Upserts[0].Slug);
        Assert.Equal("moxfield", store.Upserts[0].Platform);
        Assert.Equal("CreatorUser", store.Upserts[0].ProfileUsername);
        Assert.Equal(existing.FolderWeights, store.Upserts[0].FolderWeights);
        Assert.False(store.Upserts[0].WeightsUncurated);
        Assert.Equal(existing.ProfileUrl, store.Upserts[0].ProfileUrl);
        Assert.Equal(["build"], callOrder);
        Assert.Same(profile, model.Profile);
        Assert.NotNull(model.Report);
        Assert.Equal(2, model.Report!.DeckCount);
    }

    [Fact]
    public async Task Run_UnchangedIdentity_PreservesLastCrawled()
    {
        var existing = new CreatorProfileSource
        {
            Slug = "slug",
            Platform = "archidekt",
            ProfileUsername = "same-user",
            ProfileUrl = "https://archidekt.example/same-user",
            FolderWeights = new Dictionary<int, double>(),
            WeightsUncurated = true,
            LastCrawledUtc = new DateTimeOffset(2026, 9, 1, 12, 0, 0, TimeSpan.Zero),
            UpdatedUtc = new DateTimeOffset(2026, 9, 1, 12, 0, 0, TimeSpan.Zero),
        };
        var store = new FakeCreatorProfileSourceStore(existing);
        var controller = Build(
            store,
            buildDetailedAsync: (slug, platform, ct) => Task.FromResult(NewBuildResult(slug, platform)));

        await controller.RunAsync(new CreatorProfileInputModel
        {
            Slug = "slug",
            Username = "same-user",
            Platform = "archidekt",
        });

        Assert.Equal(existing.LastCrawledUtc, store.Upserts[0].LastCrawledUtc);
    }

    /// <summary>Verifies that editing the primary username replaces the account and clears freshness.</summary>
    [Fact]
    public async Task Run_PrimaryUsernameChanged_ReplacesAccountAndClearsStamp()
    {
        var existing = new CreatorProfileSource
        {
            Slug = "slug",
            Platform = "archidekt",
            ProfileUsername = "old-user",
            FolderWeights = new Dictionary<int, double>(),
            WeightsUncurated = true,
            LastCrawledUtc = new DateTimeOffset(2026, 9, 1, 12, 0, 0, TimeSpan.Zero),
            UpdatedUtc = new DateTimeOffset(2026, 9, 1, 12, 0, 0, TimeSpan.Zero),
        };
        var store = new FakeCreatorProfileSourceStore(existing);
        var controller = Build(
            store,
            buildDetailedAsync: (slug, platform, ct) => Task.FromResult(NewBuildResult(slug, platform)));

        await controller.RunAsync(new CreatorProfileInputModel
        {
            Slug = "slug",
            Username = "new-user",
            Platform = "archidekt",
        });

        Assert.Null(store.Upserts[0].LastCrawledUtc);
        Assert.Equal(("slug", "archidekt", "new-user", existing.ProfileUrl), Assert.Single(store.ReplacedPrimaries));
        var primary = Assert.Single(await store.ListAccountsAsync("slug"));
        Assert.True(primary.IsPrimary);
        Assert.Equal("new-user", primary.Username);
        Assert.Null(primary.LastCrawledUtc);
    }

    /// <summary>Verifies that editing the platform replaces the primary account.</summary>
    [Fact]
    public async Task Run_PrimaryPlatformChanged_ReplacesAccount()
    {
        var existing = new CreatorProfileSource
        {
            Slug = "slug",
            Platform = "archidekt",
            ProfileUsername = "same-user",
            FolderWeights = new Dictionary<int, double>(),
            WeightsUncurated = true,
            LastCrawledUtc = new DateTimeOffset(2026, 9, 1, 12, 0, 0, TimeSpan.Zero),
            UpdatedUtc = new DateTimeOffset(2026, 9, 1, 12, 0, 0, TimeSpan.Zero),
        };
        var store = new FakeCreatorProfileSourceStore(existing);
        var controller = Build(
            store,
            buildDetailedAsync: (slug, platform, ct) => Task.FromResult(NewBuildResult(slug, platform)));

        await controller.RunAsync(new CreatorProfileInputModel
        {
            Slug = "slug",
            Username = "same-user",
            Platform = "moxfield",
        });

        Assert.Null(store.Upserts[0].LastCrawledUtc);
        Assert.Equal(("slug", "moxfield", "same-user", existing.ProfileUrl), Assert.Single(store.ReplacedPrimaries));
        var primary = Assert.Single(await store.ListAccountsAsync("slug"));
        Assert.True(primary.IsPrimary);
        Assert.Equal("moxfield", primary.Platform);
        Assert.Null(primary.LastCrawledUtc);
    }

    /// <summary>Verifies that force refresh clears primary and secondary stamps while preserving identity.</summary>
    [Fact]
    public async Task Run_ForceRefresh_ClearsAllStampsKeepsPrimary()
    {
        var existing = new CreatorProfileSource
        {
            Slug = "slug",
            Platform = "archidekt",
            ProfileUsername = "same-user",
            FolderWeights = new Dictionary<int, double>(),
            WeightsUncurated = true,
            LastCrawledUtc = new DateTimeOffset(2026, 9, 1, 12, 0, 0, TimeSpan.Zero),
            UpdatedUtc = new DateTimeOffset(2026, 9, 1, 12, 0, 0, TimeSpan.Zero),
        };
        var store = new FakeCreatorProfileSourceStore(existing);
        await store.AddAccountAsync(new CreatorProfileAccount
        {
            Slug = "slug",
            Platform = "moxfield",
            Username = "secondary",
            LastCrawledUtc = existing.LastCrawledUtc,
            AddedUtc = existing.UpdatedUtc
        });
        var controller = Build(
            store,
            buildDetailedAsync: (slug, platform, ct) => Task.FromResult(NewBuildResult(slug, platform)));

        await controller.RunAsync(new CreatorProfileInputModel
        {
            Slug = "slug",
            Username = "same-user",
            Platform = "archidekt",
            ForceRefresh = true,
        });

        Assert.Null(store.Upserts[0].LastCrawledUtc);
        Assert.Equal("slug", Assert.Single(store.ClearedAccountStamps));
        Assert.Empty(store.ReplacedPrimaries);
        var accounts = await store.ListAccountsAsync("slug");
        Assert.Equal(2, accounts.Count);
        var primary = Assert.Single(accounts, account => account.IsPrimary);
        Assert.Equal("same-user", primary.Username);
        Assert.Equal("archidekt", primary.Platform);
        Assert.All(accounts, account => Assert.Null(account.LastCrawledUtc));
    }

    /// <summary>Verifies that editing the primary leaves the secondary account and stamp intact.</summary>
    [Fact]
    public async Task Run_ExistingBuilderDifferentUsername_NeverAddsSecondAccount()
    {
        var existing = ExistingSourceForAccountTests("old-user");
        var store = new FakeCreatorProfileSourceStore(existing);
        await store.AddAccountAsync(new CreatorProfileAccount
        {
            Slug = existing.Slug,
            Platform = "moxfield",
            Username = "secondary",
            AddedUtc = existing.UpdatedUtc,
            LastCrawledUtc = existing.LastCrawledUtc
        });
        var sut = Build(store);

        var result = await sut.RunAsync(new CreatorProfileInputModel
        {
            Slug = existing.Slug,
            Username = "new-user",
            Platform = existing.Platform
        });

        Assert.Null(result.ErrorMessage);
        var added = Assert.Single(store.AddedAccounts);
        Assert.Equal("secondary", added.Username);
        var accounts = await store.ListAccountsAsync(existing.Slug);
        Assert.Equal(2, accounts.Count);
        Assert.Equal("new-user", Assert.Single(accounts, account => account.IsPrimary).Username);
        Assert.Equal(existing.LastCrawledUtc, Assert.Single(accounts, account => !account.IsPrimary).LastCrawledUtc);
    }

    /// <summary>Verifies that both metadata and primary changes are visible to measurement.</summary>
    [Fact]
    public async Task Run_DisplayNameAndPrimaryChangedTogether_PersistsBoth()
    {
        var existing = ExistingSourceForAccountTests("old-user") with { DisplayName = "Original name" };
        var store = new FakeCreatorProfileSourceStore(existing);
        var sut = Build(store, buildDetailedAsync: async (slug, platform, cancellationToken) =>
        {
            var source = await store.GetBySlugAsync(slug, cancellationToken);
            Assert.Equal("New name", source!.DisplayName);
            Assert.Equal("new-user", source.ProfileUsername);
            Assert.Equal("moxfield", platform);
            return NewBuildResult(slug, platform);
        });

        var result = await sut.RunAsync(new CreatorProfileInputModel
        {
            Slug = existing.Slug,
            Username = "new-user",
            Platform = "moxfield",
            DisplayName = "New name"
        });

        Assert.Null(result.ErrorMessage);
        Assert.Equal("New name", result.DisplayName);
        var saved = Assert.Single(store.Upserts);
        Assert.Equal("New name", saved.DisplayName);
        Assert.Equal("new-user", saved.ProfileUsername);
        Assert.Equal("moxfield", saved.Platform);
    }

    /// <summary>Verifies that force refresh clears the stamp copied from a legacy source.</summary>
    [Fact]
    public async Task Run_ForceRefreshLegacySource_ClearsMaterializedPrimaryStamp()
    {
        var existing = ExistingSourceForAccountTests("old-user");
        // Why: Passing the source to the fake constructor alone leaves the primary account unmaterialized.
        var store = new FakeCreatorProfileSourceStore(existing);
        var sut = Build(store);

        var result = await sut.RunAsync(new CreatorProfileInputModel
        {
            Slug = existing.Slug,
            Username = existing.ProfileUsername,
            Platform = existing.Platform,
            ForceRefresh = true
        });

        Assert.Null(result.ErrorMessage);
        Assert.Equal(existing.Slug, Assert.Single(store.ClearedAccountStamps));
        Assert.Empty(store.ReplacedPrimaries);
        Assert.Null(Assert.Single(await store.ListAccountsAsync(existing.Slug)).LastCrawledUtc);
        Assert.Null(Assert.Single(store.Upserts).LastCrawledUtc);
    }

    /// <summary>Verifies that an ASCII case-only edit preserves account identity and freshness.</summary>
    [Fact]
    public async Task Run_AsciiCaseOnlyChange_UpdatesAccountCasing()
    {
        var existing = ExistingSourceForAccountTests("some-user");
        var store = new FakeCreatorProfileSourceStore(existing);
        await store.ListAccountsAsync(existing.Slug);
        var sut = Build(store);

        var result = await sut.RunAsync(new CreatorProfileInputModel
        {
            Slug = existing.Slug,
            Username = "Some-User",
            Platform = existing.Platform
        });

        Assert.Null(result.ErrorMessage);
        Assert.Empty(store.ReplacedPrimaries);
        var account = Assert.Single(await store.ListAccountsAsync(existing.Slug));
        Assert.Equal("Some-User", account.Username);
        Assert.Equal(existing.LastCrawledUtc, account.LastCrawledUtc);
        Assert.Equal(existing.LastCrawledUtc, Assert.Single(store.Upserts).LastCrawledUtc);
    }

    /// <summary>Verifies that non-ASCII case differences identify distinct accounts.</summary>
    [Fact]
    public async Task Run_NonAsciiCaseOnlyChange_TakesReplacePath()
    {
        var existing = ExistingSourceForAccountTests("Élodie");
        var store = new FakeCreatorProfileSourceStore(existing);
        var sut = Build(store);

        var result = await sut.RunAsync(new CreatorProfileInputModel
        {
            Slug = existing.Slug,
            Username = "élodie",
            Platform = existing.Platform
        });

        Assert.Null(result.ErrorMessage);
        Assert.Equal("élodie", Assert.Single(store.ReplacedPrimaries).Username);
        var account = Assert.Single(await store.ListAccountsAsync(existing.Slug));
        Assert.Equal("élodie", account.Username);
        Assert.Null(account.LastCrawledUtc);
    }

    /// <summary>Verifies that a duplicate account returns an operator error.</summary>
    [Fact]
    public async Task AddAccount_Duplicate_ReturnsError()
    {
        var store = new FakeCreatorProfileSourceStore(ExistingSourceForAccountTests("Snail"));
        var coordinator = Build(store);

        var error = await coordinator.AddAccountAsync(" SLUG ", " ARCHIDEKT ", " snail ");

        Assert.Equal("Account already on this builder.", error);
        Assert.Empty(store.AddedAccounts);
    }

    /// <summary>Verifies that a profile must exist before adding another account.</summary>
    [Fact]
    public async Task AddAccount_NoSource_ReturnsError()
    {
        var store = new FakeCreatorProfileSourceStore();
        var coordinator = Build(store);

        var error = await coordinator.AddAccountAsync("slug", "moxfield", "other");

        Assert.Equal("Run the profile once before adding accounts.", error);
        Assert.Empty(store.AddedAccounts);
    }

    /// <summary>Verifies that suppression blocks account additions before any write.</summary>
    [Fact]
    public async Task AddAccount_SuppressedBuilder_ReturnsErrorAndWritesNothing()
    {
        var store = new FakeCreatorProfileSourceStore(ExistingSourceForAccountTests("snail"));
        var suppressionStore = new FakeCreatorSuppressionStore();
        suppressionStore.Suppressed.Add("slug");
        var coordinator = Build(store, suppressionStore: suppressionStore);

        var error = await coordinator.AddAccountAsync(" SLUG ", "moxfield", "other");

        Assert.Equal("This creator is suppressed and cannot be rebuilt.", error);
        Assert.Empty(store.AddedAccounts);
        Assert.Empty(store.Upserts);
    }

    /// <summary>Verifies that suppression blocks removal and cache-only measurement.</summary>
    [Fact]
    public async Task RemoveAccount_SuppressedBuilder_ReturnsErrorAndDoesNotRemeasure()
    {
        var store = new FakeCreatorProfileSourceStore(ExistingSourceForAccountTests("snail"));
        await store.AddAccountAsync(new CreatorProfileAccount
        {
            Slug = "slug",
            Platform = "moxfield",
            Username = "other",
            AddedUtc = DateTimeOffset.UnixEpoch,
        });
        var suppressionStore = new FakeCreatorSuppressionStore();
        suppressionStore.Suppressed.Add("slug");
        var coordinator = Build(
            store,
            suppressionStore: suppressionStore,
            measureFromCacheAsync: (_, _, _) => throw new InvalidOperationException("Unexpected measurement."));

        var result = await coordinator.RemoveAccountAsync(" SLUG ", "moxfield", "other");

        Assert.Equal("This creator is suppressed and cannot be rebuilt.", result.Error);
        Assert.Empty(store.RemovedAccounts);
        Assert.Equal(2, (await store.ListAccountsAsync("slug")).Count);
    }

    /// <summary>Verifies that an unknown account cannot trigger removal or cache-only measurement.</summary>
    [Fact]
    public async Task RemoveAccount_UnknownAccount_ReturnsErrorWithoutRemeasure()
    {
        var store = new FakeCreatorProfileSourceStore(ExistingSourceForAccountTests("snail"));
        var coordinator = Build(
            store,
            measureFromCacheAsync: (_, _, _) => throw new InvalidOperationException("Unexpected measurement."));

        var result = await coordinator.RemoveAccountAsync("slug", "archidekt", "unknown");

        Assert.Equal("No such account on this builder.", result.Error);
        Assert.Empty(store.RemovedAccounts);
        Assert.Equal("snail", Assert.Single(await store.ListAccountsAsync("slug")).Username);
    }

    /// <summary>Verifies that removal of the final account leaves the profile intact.</summary>
    [Fact]
    public async Task RemoveAccount_LastAccount_ReturnsError()
    {
        var store = new FakeCreatorProfileSourceStore(ExistingSourceForAccountTests("snail"));
        var coordinator = Build(store, measureFromCacheAsync: (_, _, _) => throw new InvalidOperationException("Unexpected measurement."));

        var result = await coordinator.RemoveAccountAsync("slug", "archidekt", "snail");

        Assert.Equal("A deck builder needs at least one account.", result.Error);
        Assert.Empty(store.RemovedAccounts);
    }

    /// <summary>Verifies that removal remeasurement retries when the timed-out build saved tag results.</summary>
    [Fact]
    public async Task RemoveAccount_TagProgressAfterMeasurementTimeout_RetriesAndReturnsProfile()
    {
        var store = new FakeCreatorProfileSourceStore(ExistingSourceForAccountTests("snail"));
        await store.AddAccountAsync(new CreatorProfileAccount
        {
            Slug = "slug",
            Platform = "moxfield",
            Username = "other",
            AddedUtc = new DateTimeOffset(2026, 9, 2, 12, 0, 0, TimeSpan.Zero),
        });
        var cache = new FakeTagProgressCache([2]);
        var profile = NewProfile("slug", "moxfield");
        int attempts = 0;
        var coordinator = Build(
            store,
            runTimeout: TimeSpan.FromMilliseconds(100),
            measureFromCacheAsync: async (slug, platform, ct) =>
            {
                Assert.Equal("moxfield", platform);
                Assert.Single(store.RemovedAccounts);
                ct.ThrowIfCancellationRequested();
                if (++attempts == 1)
                {
                    await Task.Delay(Timeout.Infinite, ct);
                }

                return NewBuildResult(slug, platform, profile);
            },
            cardTagCache: cache);

        var result = await coordinator.RemoveAccountAsync("slug", "archidekt", "snail");

        Assert.Null(result.Error);
        Assert.Same(profile, result.Profile);
        Assert.Equal(2, attempts);
        Assert.Equal(1, cache.CountCalls);
    }

    /// <summary>Verifies that removal commits before measuring with the promoted platform and returns the measurement.</summary>
    [Fact]
    public async Task RemoveAccount_ReturnsMeasurementFromCacheWithPromotedPrimaryPlatform()
    {
        var store = new FakeCreatorProfileSourceStore(ExistingSourceForAccountTests("snail"));
        await store.AddAccountAsync(new CreatorProfileAccount
        {
            Slug = "slug",
            Platform = "moxfield",
            Username = "other",
            AddedUtc = new DateTimeOffset(2026, 9, 2, 12, 0, 0, TimeSpan.Zero)
        });
        var measurement = NewBuildResult("slug", "moxfield");
        var measureCalls = 0;
        var coordinator = Build(
            store,
            buildDetailedAsync: (_, _, _) => throw new InvalidOperationException("Unexpected crawl."),
            measureFromCacheAsync: async (slug, platform, cancellationToken) =>
            {
                measureCalls++;
                Assert.True(cancellationToken.CanBeCanceled);
                Assert.Single(store.RemovedAccounts);
                Assert.Equal("slug", slug);
                Assert.Equal("moxfield", platform);
                var source = await store.GetBySlugAsync(slug, cancellationToken);
                Assert.NotNull(source);
                Assert.Equal("other", source.ProfileUsername);
                return measurement;
            });

        var result = await coordinator.RemoveAccountAsync("slug", " ARCHIDEKT ", "SNAIL");

        Assert.Null(result.Error);
        Assert.Same(measurement.Profile, result.Profile);
        var report = Assert.IsType<DeckTendenciesReport>(result.Report);
        Assert.Equal(measurement.Samples.Count, report.DeckCount);
        Assert.Contains(report.Decks, deck => deck.DeckId == measurement.Samples[0].DeckId);
        Assert.Equal(1, measureCalls);
    }

    /// <summary>Excluding a cached deck saves the override without measuring.</summary>
    [Fact]
    public async Task SetDeckIncluded_Excluding_SavesOverrideWithoutMeasurement()
    {
        using var fixture = new DeckActionFixture();
        await fixture.SeedManualDeckAsync("123");
        await fixture.SeedManualDeckAsync("456");

        AccountChangeResult result = await fixture.Coordinator.SetDeckIncludedAsync(DeckActionFixture.Slug, "123", false);

        Assert.Null(result.Error);
        Assert.Null(result.Profile);
        Assert.Null(result.Report);
        Assert.Equal(0, fixture.MeasurementCalls);
        var selection = Assert.Single(await fixture.CacheStore.GetSelectionsAsync(DeckActionFixture.Slug));
        Assert.Equal("123", selection.DeckId);
        Assert.False(selection.IncludedOverride);
        Assert.Equal(0, fixture.ListingCalls);
    }

    /// <summary>An override requires a cached deck and a refused write skips measurement.</summary>
    [Fact]
    public async Task SetDeckIncluded_UnknownDeck_ReturnsErrorNoMeasure()
    {
        using var fixture = new DeckActionFixture();

        AccountChangeResult result = await fixture.Coordinator.SetDeckIncludedAsync(DeckActionFixture.Slug, "123", false);

        Assert.Equal("No such deck on this builder.", result.Error);
        Assert.Null(result.Report);
        Assert.Null(await fixture.ProfileStore.GetBySlugAsync(DeckActionFixture.Slug));
        Assert.Equal(0, fixture.ListingCalls);
    }

    /// <summary>A successful URL import saves the manual deck without measuring.</summary>
    [Fact]
    public async Task AddManualDeck_Valid_SavesDeckWithoutMeasurement()
    {
        using var fixture = new DeckActionFixture();
        const string url = "https://archidekt.com/decks/123/manual";

        AccountChangeResult result = await fixture.Coordinator.AddManualDeckAsync(DeckActionFixture.Slug, url);

        Assert.Null(result.Error);
        Assert.Null(result.Profile);
        Assert.Null(result.Report);
        Assert.Equal(0, fixture.MeasurementCalls);
        Assert.Equal(url, Assert.Single(await fixture.CacheStore.GetManualDecksAsync(DeckActionFixture.Slug)).DeckUrl);
        Assert.Equal(0, fixture.ListingCalls);
    }

    /// <summary>The crawler's import error is returned without measuring the profile.</summary>
    [Fact]
    public async Task AddManualDeck_ImportError_ReturnsErrorNoMeasure()
    {
        using var fixture = new DeckActionFixture();

        AccountChangeResult result = await fixture.Coordinator.AddManualDeckAsync(DeckActionFixture.Slug, "https://example.com/decks/123");

        Assert.Equal("Enter a valid Archidekt or Moxfield deck URL.", result.Error);
        Assert.Null(result.Report);
        Assert.Null(await fixture.ProfileStore.GetBySlugAsync(DeckActionFixture.Slug));
        Assert.Empty(await fixture.CacheStore.GetManualDecksAsync(DeckActionFixture.Slug));
        Assert.Equal(0, fixture.ListingCalls);
    }

    /// <summary>Removing a manual deck saves the removal without measuring.</summary>
    [Fact]
    public async Task RemoveManualDeck_SavesRemovalWithoutMeasurement()
    {
        using var fixture = new DeckActionFixture();
        await fixture.SeedManualDeckAsync("123");
        await fixture.SeedManualDeckAsync("456");

        AccountChangeResult result = await fixture.Coordinator.RemoveManualDeckAsync(DeckActionFixture.Slug, "123");

        Assert.Null(result.Error);
        Assert.Null(result.Profile);
        Assert.Null(result.Report);
        Assert.Equal(0, fixture.MeasurementCalls);
        Assert.Equal("456", Assert.Single(await fixture.CacheStore.GetManualDecksAsync(DeckActionFixture.Slug)).DeckId);
        Assert.Equal(0, fixture.ListingCalls);
    }

    /// <summary>Removing an account still re-measures the profile through the cached report path.</summary>
    [Fact]
    public async Task RemoveAccount_StillRemeasures()
    {
        using var fixture = new DeckActionFixture();
        await fixture.SeedManualDeckAsync("123");
        await fixture.SourceStore.AddAccountAsync(new CreatorProfileAccount
        {
            Slug = DeckActionFixture.Slug,
            Platform = "moxfield",
            Username = "other",
            AddedUtc = new DateTimeOffset(2026, 9, 2, 12, 0, 0, TimeSpan.Zero)
        });

        AccountChangeResult result = await fixture.Coordinator.RemoveAccountAsync(DeckActionFixture.Slug, "moxfield", "other");

        AssertRemainingDeck(result, "123");
        Assert.Equal("snail", Assert.Single(await fixture.SourceStore.ListAccountsAsync(DeckActionFixture.Slug)).Username);
        Assert.Equal(0, fixture.ListingCalls);
    }

    private static void AssertRemainingDeck(AccountChangeResult result, string deckId)
    {
        Assert.Null(result.Error);
        Assert.Equal(1, Assert.IsType<CreatorStyleProfile>(result.Profile).MinDecks);
        var report = Assert.IsType<DeckTendenciesReport>(result.Report);
        Assert.Equal(1, report.DeckCount);
        Assert.Equal(deckId, Assert.Single(report.Decks).DeckId);
    }

    private sealed class DeckActionFixture : IDisposable
    {
        public const string Slug = "slug";

        private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory();
        private readonly DeckActionServices _services = new();
        private readonly CreatorProfileDeckCrawler _crawler;

        public DeckActionFixture()
        {
            var source = ExistingSourceForAccountTests("snail");
            var clock = new FakeSuppressionTimeProvider(source.UpdatedUtc);
            SourceStore = new FakeCreatorProfileSourceStore(source);
            CacheStore = new CreatorDeckCacheStore(Path.Combine(_directory.FullName, "cache.sqlite"));
            ProfileStore = new CreatorStyleProfileStore(Path.Combine(_directory.FullName, "profiles.sqlite"));
            var knowledge = new CategoryKnowledgeRepository(RelationalDatabaseConnection.FromSqlitePath(
                Path.Combine(_directory.FullName, "knowledge.sqlite")));
            _crawler = new CreatorProfileDeckCrawler(_services, _services, _services, _services,
                new MoxfieldRequestPacer(TimeSpan.Zero), SourceStore, CacheStore, CacheStore, nowUtc: clock.GetUtcNow);
            var builder = new MeasuredStyleProfileBuilder(_crawler, new CreatorDeckCategoryResolver(knowledge, _services),
                knowledge, _services, _services, ProfileStore, SourceStore, CacheStore, CacheStore, logger: null, nowUtc: clock.GetUtcNow);
            Coordinator = new CreatorProfileCoordinator(
                SourceStore, builder.BuildDetailedAsync, clock, logger: null, runTimeout: null,
                suppressionGate: new FakeCreatorSuppressionGate(new FakeCreatorSuppressionStore()),
                measureFromCacheAsync: (slug, platform, cancellationToken) =>
                {
                    MeasurementCalls++;
                    return builder.BuildDetailedFromCacheAsync(slug, platform, cancellationToken);
                },
                curationStore: CacheStore,
                importManualDeckAsync: _crawler.ImportManualDeckAsync);
        }

        public FakeCreatorProfileSourceStore SourceStore { get; }
        public CreatorDeckCacheStore CacheStore { get; }
        public CreatorStyleProfileStore ProfileStore { get; }
        public CreatorProfileCoordinator Coordinator { get; }
        public int ListingCalls => _services.ListingCalls;
        public int MeasurementCalls { get; private set; }

        public async Task SeedManualDeckAsync(string deckId)
        {
            ManualDeckImportResult result = await _crawler.ImportManualDeckAsync(Slug, $"https://archidekt.com/decks/{deckId}/manual");
            Assert.Null(result.Error);
            Assert.Equal(deckId, result.DeckId);
        }

        public void Dispose()
        {
            foreach (FileInfo database in _directory.EnumerateFiles("*.sqlite"))
            {
                using var connection = new SqliteConnection($"Data Source={database.FullName}");
                SqliteConnection.ClearPool(connection);
            }

            _directory.Delete(recursive: true);
        }
    }

    private sealed class DeckActionServices : IArchidektOwnerClient, IArchidektDeckImporter, IMoxfieldOwnerClient,
        IMoxfieldDeckImporter, IScryfallTaggerLookupService, ICommanderSpellbookService, IScryfallCardResolver
    {
        public int ListingCalls { get; private set; }

        public Task<string?> ResolveUsernameAsync(string usernameOrUrl, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("Cache-only measurement must not resolve an owner.");

        Task<ArchidektDeckListResult> IArchidektOwnerClient.ListDeckSummariesAsync(string ownerUsername, CancellationToken cancellationToken)
        {
            ListingCalls++;
            return Task.FromResult(new ArchidektDeckListResult { Decks = [], HasUpstreamFailure = false });
        }

        Task<MoxfieldDeckListResult> IMoxfieldOwnerClient.ListDeckSummariesAsync(string username, CancellationToken cancellationToken)
        {
            ListingCalls++;
            return Task.FromResult(new MoxfieldDeckListResult { Decks = [], HasUpstreamFailure = false });
        }

        public Task<List<DeckEntry>> ImportAsync(string urlOrDeckId, CancellationToken cancellationToken = default)
        {
            // Why: Each deck has 100 cards and shares only a basic land name with other decks.
            return Task.FromResult(Enumerable.Range(1, 20)
                .Select(number => NewEntry($"Deck {urlOrDeckId} card {number}", "mainboard"))
                .Append(NewEntry("Plains", "mainboard") with { Quantity = 80 })
                .ToList());
        }

        public Task<MoxfieldImportResult> ImportWithSourceAsync(string urlOrDeckId, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("The fixture only imports Archidekt decks.");

        public Task<IReadOnlyList<string>> LookupOracleTagsAsync(string cardName, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<string>>([]);

        public Task<CommanderSpellbookResult?> FindCombosAsync(IReadOnlyList<DeckEntry> entries, CancellationToken cancellationToken = default)
            => Task.FromResult<CommanderSpellbookResult?>(null);

        public Task<ScryfallCard?> ResolveSingleAsync(string cardName, CancellationToken cancellationToken)
            => Task.FromResult<ScryfallCard?>(null);

        public Task<ScryfallCard?> SearchFallbackCardAsync(string cardName, CancellationToken cancellationToken)
            => Task.FromResult<ScryfallCard?>(null);

        public Task<ScryfallCard?> SearchPrintingFallbackCardAsync(string cardName, CancellationToken cancellationToken)
            => Task.FromResult<ScryfallCard?>(null);

        public Task<RestResponse<ScryfallCollectionResponse>> ExecuteCollectionAsync(
            RestRequest request, CancellationToken cancellationToken, Action? onRequestAdmitted)
            => Task.FromResult(new RestResponse<ScryfallCollectionResponse>(request)
            {
                StatusCode = HttpStatusCode.OK,
                Data = new ScryfallCollectionResponse([], null)
            });
    }

    private static CreatorProfileSource ExistingSourceForAccountTests(string username)
        => new()
        {
            Slug = "slug",
            Platform = "archidekt",
            ProfileUsername = username,
            FolderWeights = new Dictionary<int, double>(),
            WeightsUncurated = true,
            LastCrawledUtc = new DateTimeOffset(2026, 9, 1, 12, 0, 0, TimeSpan.Zero),
            UpdatedUtc = new DateTimeOffset(2026, 9, 1, 12, 0, 0, TimeSpan.Zero)
        };

    [Fact]
    public async Task Run_BuildCanceled_ReRendersWithTimeoutMessage_AndNoReport()
    {
        var store = new FakeCreatorProfileSourceStore();
        var controller = Build(
            store,
            buildDetailedAsync: (slug, platform, ct) => Task.FromException<MeasuredStyleBuildResult>(new OperationCanceledException()));

        var result = await controller.RunAsync(new CreatorProfileInputModel
        {
            Slug = "slug",
            Username = "user",
            Platform = "archidekt",
        });

        var model = Assert.IsType<CreatorProfileViewModel>(result);
        Assert.NotNull(model.ErrorMessage);
        Assert.Contains("timed out", model.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        Assert.Null(model.Report);
        Assert.Null(model.Profile);
    }

    [Fact]
    public async Task Run_BuildThrowsGeneralException_ReRendersWithFailureMessage_AndNoReport()
    {
        var store = new FakeCreatorProfileSourceStore();
        var controller = Build(
            store,
            buildDetailedAsync: (slug, platform, ct) => Task.FromException<MeasuredStyleBuildResult>(new InvalidOperationException("boom")));

        var result = await controller.RunAsync(new CreatorProfileInputModel
        {
            Slug = "slug",
            Username = "user",
            Platform = "archidekt",
        });

        var model = Assert.IsType<CreatorProfileViewModel>(result);
        Assert.NotNull(model.ErrorMessage);
        Assert.DoesNotContain("timed out", model.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        Assert.Null(model.Report);
        Assert.Null(model.Profile);
    }

    [Fact]
    public async Task Run_BuildReturnsZeroSamples_RendersReportWithZeroDeckCount_DoesNotThrow()
    {
        var store = new FakeCreatorProfileSourceStore();
        var emptyResult = new MeasuredStyleBuildResult
        {
            Profile = NewProfile("slug", "archidekt"),
            Samples = [],
            CardCategories = new Dictionary<string, IReadOnlyList<string>>(),
            Baseline = new GlobalCategoryBaseline
            {
                TotalDecks = 0,
                DecksWithCategory = new Dictionary<string, int>(),
                DecksWithCategoryPair = new Dictionary<string, int>(),
            },
        };
        var controller = Build(
            store,
            buildDetailedAsync: (slug, platform, ct) => Task.FromResult(emptyResult));

        var result = await controller.RunAsync(new CreatorProfileInputModel
        {
            Slug = "slug",
            Username = "user",
            Platform = "archidekt",
        });

        var model = Assert.IsType<CreatorProfileViewModel>(result);
        Assert.NotNull(model.Report);
        Assert.Equal(0, model.Report!.DeckCount);
        Assert.Null(model.ErrorMessage);
    }

    /// <summary>Verifies that a coordinator without a tag cache keeps the single-attempt timeout.</summary>
    [Fact]
    public async Task Run_BuildDelegateBlocksPastShortTestTimeout_ReRendersWithTimeoutMessage()
    {
        var store = new FakeCreatorProfileSourceStore();
        int attempts = 0;
        var controller = Build(
            store,
            buildDetailedAsync: async (slug, platform, ct) =>
            {
                attempts++;
                await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);
                return NewBuildResult(slug, platform);
            },
            runTimeout: TimeSpan.FromMilliseconds(50));

        var result = await controller.RunAsync(new CreatorProfileInputModel
        {
            Slug = "slug",
            Username = "user",
            Platform = "archidekt",
        });

        var model = Assert.IsType<CreatorProfileViewModel>(result);
        Assert.Equal(1, attempts);
        Assert.NotNull(model.ErrorMessage);
        Assert.Contains("timed out", model.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Verifies that tag progress allows a fresh attempt that can return a profile.</summary>
    [Fact]
    public async Task Run_TagProgressAfterTimeout_RetriesAndReturnsProfile()
    {
        var store = new FakeCreatorProfileSourceStore();
        var cache = new FakeTagProgressCache([2]);
        var profile = NewProfile("slug", "archidekt");
        int attempts = 0;
        var coordinator = Build(
            store,
            buildDetailedAsync: async (slug, platform, ct) =>
            {
                ct.ThrowIfCancellationRequested();
                if (++attempts == 1)
                {
                    await Task.Delay(Timeout.Infinite, ct);
                }

                return NewBuildResult(slug, platform, profile);
            },
            runTimeout: TimeSpan.FromMilliseconds(100),
            cardTagCache: cache);

        var result = await coordinator.RunAsync(new CreatorProfileInputModel
        {
            Slug = "slug",
            Username = "user",
            Platform = "archidekt",
        });

        Assert.Same(profile, result.Profile);
        Assert.Null(result.ErrorMessage);
        Assert.Equal(2, attempts);
        Assert.Equal(1, cache.CountCalls);
        Assert.Single(store.Upserts);
    }

    /// <summary>Verifies that a timeout with no saved tags stops after one attempt.</summary>
    [Fact]
    public async Task Run_NoTagProgressAfterTimeout_StopsWithoutSavedTagMessage()
    {
        var cache = new FakeTagProgressCache([0]);
        int attempts = 0;
        var coordinator = Build(
            buildDetailedAsync: async (slug, platform, ct) =>
            {
                attempts++;
                await Task.Delay(Timeout.Infinite, ct);
                return NewBuildResult(slug, platform);
            },
            runTimeout: TimeSpan.FromMilliseconds(100),
            cardTagCache: cache);

        var result = await coordinator.RunAsync(new CreatorProfileInputModel
        {
            Slug = "slug",
            Username = "user",
            Platform = "archidekt",
        });

        Assert.Equal(1, attempts);
        Assert.Equal(1, cache.CountCalls);
        Assert.Equal("Creator crawl and measurement timed out. Try again in a moment.", result.ErrorMessage);
    }

    /// <summary>Verifies that tag progress uses the wall-clock attempt start regardless of the profile clock.</summary>
    [Fact]
    public async Task Run_AttemptTimeout_ChecksTagProgressSinceWallClockStart()
    {
        var profileClock = new FakeSuppressionTimeProvider(new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var cache = new FakeTagProgressCache([0]);
        var coordinator = Build(
            buildDetailedAsync: async (slug, platform, ct) =>
            {
                await Task.Delay(Timeout.Infinite, ct);
                return NewBuildResult(slug, platform);
            },
            timeProvider: profileClock,
            runTimeout: TimeSpan.FromMilliseconds(250),
            cardTagCache: cache);

        var beforeRun = DateTimeOffset.UtcNow;
        await coordinator.RunAsync(new CreatorProfileInputModel
        {
            Slug = "slug",
            Username = "user",
            Platform = "archidekt",
        });
        var afterRun = DateTimeOffset.UtcNow;

        Assert.Equal(1, cache.CountCalls);
        Assert.InRange(cache.LastCountSinceUtc, beforeRun.AddMinutes(-2), afterRun.AddMinutes(2));
    }

    /// <summary>Verifies the attempt cap and that earlier progress is reported even if the last attempt saved nothing.</summary>
    [Theory]
    [InlineData(new int[] { 5, 0 }, 5)]
    [InlineData(new int[] { 5, 2, 3, 7 }, 17)]
    public async Task Run_TagProgressThenFinalTimeout_ReportsAttemptsAndTotalSaved(int[] counts, int expectedSaved)
    {
        int expectedAttempts = counts.Length;
        var cache = new FakeTagProgressCache(counts);
        int attempts = 0;
        var coordinator = Build(
            buildDetailedAsync: async (slug, platform, ct) =>
            {
                attempts++;
                await Task.Delay(Timeout.Infinite, ct);
                return NewBuildResult(slug, platform);
            },
            runTimeout: TimeSpan.FromMilliseconds(100),
            cardTagCache: cache);

        var result = await coordinator.RunAsync(new CreatorProfileInputModel
        {
            Slug = "slug",
            Username = "user",
            Platform = "archidekt",
        });

        Assert.Equal(expectedAttempts, attempts);
        Assert.Equal(expectedAttempts, cache.CountCalls);
        Assert.Equal(
            $"Timed out after {expectedAttempts} attempts while looking up card tags. "
                + $"{expectedSaved} card tags were saved, so the next run continues from there — select Run Crawl + Measure again.",
            result.ErrorMessage);
    }

    /// <summary>Verifies that a build cancellation before the attempt timeout does not trigger continuation.</summary>
    [Fact]
    public async Task Run_BuildCanceledBeforeAttemptTimeout_DoesNotCheckTagProgressOrRetry()
    {
        var cache = new FakeTagProgressCache([2, 0]);
        int attempts = 0;
        var coordinator = Build(
            buildDetailedAsync: (_, _, ct) =>
            {
                attempts++;
                Assert.False(ct.IsCancellationRequested);
                return Task.FromException<MeasuredStyleBuildResult>(new TaskCanceledException());
            },
            runTimeout: TimeSpan.FromMinutes(1),
            cardTagCache: cache);

        var result = await coordinator.RunAsync(new CreatorProfileInputModel
        {
            Slug = "slug",
            Username = "user",
            Platform = "archidekt",
        });

        Assert.Equal(1, attempts);
        Assert.Equal(0, cache.CountCalls);
        Assert.Equal("Creator crawl and measurement timed out. Try again in a moment.", result.ErrorMessage);
    }

    /// <summary>Verifies that caller cancellation stops without checking the cache or retrying.</summary>
    [Fact]
    public async Task Run_CallerCancellation_DoesNotCheckTagProgressOrRetry()
    {
        using var callerCts = new CancellationTokenSource();
        var cache = new FakeTagProgressCache([2]);
        int attempts = 0;
        var coordinator = Build(
            buildDetailedAsync: async (slug, platform, ct) =>
            {
                attempts++;
                callerCts.Cancel();
                await Task.Delay(Timeout.Infinite, ct);
                return NewBuildResult(slug, platform);
            },
            runTimeout: TimeSpan.FromMilliseconds(100),
            cardTagCache: cache);

        var result = await coordinator.RunAsync(new CreatorProfileInputModel
        {
            Slug = "slug",
            Username = "user",
            Platform = "archidekt",
        }, callerCts.Token);

        Assert.Equal(1, attempts);
        Assert.Equal(0, cache.CountCalls);
        Assert.Equal("Creator crawl and measurement was canceled.", result.ErrorMessage);
    }

    [Fact]
    public async Task Run_SuppressedCreator_ReturnsRefusalWithoutBuildOrUpsert()
    {
        var store = new FakeCreatorProfileSourceStore();
        var suppressionStore = new FakeCreatorSuppressionStore();
        suppressionStore.Suppressed.Add("suppressed");
        var calls = new List<string>();
        var controller = Build(store, (slug, platform, ct) => { calls.Add("build"); return Task.FromResult(NewBuildResult(slug, platform)); }, suppressionStore: suppressionStore);

        var result = await controller.RunAsync(new CreatorProfileInputModel { Slug = "suppressed", Username = "user", Platform = "archidekt" });

        var model = Assert.IsType<CreatorProfileViewModel>(result);
        Assert.Equal("This creator is suppressed and cannot be rebuilt.", model.ErrorMessage);
        Assert.Empty(calls);
        Assert.Empty(store.Upserts);

        var control = await controller.RunAsync(new CreatorProfileInputModel { Slug = "control", Username = "user", Platform = "archidekt" });
        Assert.IsType<CreatorProfileViewModel>(control);
        Assert.Single(calls);
        Assert.Single(store.Upserts);
    }

    [Fact]
    public async Task Run_LinkedSuppressedCreator_ReturnsRefusalWhileUnrelatedControlBuilds()
    {
        var store = new FakeCreatorProfileSourceStore();
        ICreatorSuppressionGate gate = CreatorSuppressionGateFixture.LinkedRepresentation("requested-slug", "linked-display");
        var calls = new List<string>();
        var controller = Build(
            store,
            (slug, platform, ct) => { calls.Add(slug); return Task.FromResult(NewBuildResult(slug, platform)); },
            suppressionGate: gate);

        Assert.True(await gate.IsSuppressedAsync("requested-slug"));

        var suppressed = await controller.RunAsync(new CreatorProfileInputModel { Slug = "requested-slug", Username = "user", Platform = "archidekt" });
        var model = Assert.IsType<CreatorProfileViewModel>(suppressed);
        Assert.Equal("This creator is suppressed and cannot be rebuilt.", model.ErrorMessage);

        var control = await controller.RunAsync(new CreatorProfileInputModel { Slug = "control", Username = "user", Platform = "archidekt" });
        Assert.IsType<CreatorProfileViewModel>(control);
        Assert.Equal(["control"], calls);
        Assert.Single(store.Upserts);
    }

    [Fact]
    public async Task Run_SuppressedCreator_HidesStoredProfileData()
    {
        var existing = new CreatorProfileSource { Slug = "suppressed", Platform = "archidekt", ProfileUsername = "stored-user", ProfileUrl = "https://example.test/private", FolderWeights = new Dictionary<int, double>(), UpdatedUtc = DateTimeOffset.UtcNow };
        var store = new FakeCreatorProfileSourceStore(existing);
        var suppressionStore = new FakeCreatorSuppressionStore();
        suppressionStore.Suppressed.Add("suppressed");
        var controller = Build(store, suppressionStore: suppressionStore);

        var result = await controller.RunAsync(new CreatorProfileInputModel { Slug = "suppressed", Username = "submitted-user", Platform = "archidekt" });

        var model = Assert.IsType<CreatorProfileViewModel>(result);
        Assert.Equal("This creator is suppressed and cannot be rebuilt.", model.ErrorMessage);
        Assert.Null(model.Profile);
        Assert.Null(model.Report);
        Assert.Equal("submitted-user", model.Username);
        Assert.Empty(store.Upserts);

        var control = new CreatorProfileSource { Slug = "control", Platform = "archidekt", ProfileUsername = "control-user", ProfileUrl = "https://example.test/control", FolderWeights = new Dictionary<int, double>(), UpdatedUtc = DateTimeOffset.UtcNow };
        var controlStore = new FakeCreatorProfileSourceStore(control);
        var controlResult = await Build(controlStore, suppressionStore: new FakeCreatorSuppressionStore()).RunAsync(new CreatorProfileInputModel { Slug = "control", Username = "control-user", Platform = "archidekt" });
        var controlModel = Assert.IsType<CreatorProfileViewModel>(controlResult);
        Assert.Equal("control", controlModel.Profile?.Slug);
        Assert.Equal("archidekt", controlModel.Profile?.Platform);
    }

    [Fact]
    public async Task Run_SuppressionReadFailure_ReturnsNoticeWithoutBuildOrUpsert()
    {
        var readableStore = new FakeCreatorProfileSourceStore();
        var readableCalls = new List<string>();
        var readableController = Build(readableStore, (slug, platform, ct) => { readableCalls.Add("build"); return Task.FromResult(NewBuildResult(slug, platform)); }, suppressionStore: new FakeCreatorSuppressionStore());
        Assert.IsType<CreatorProfileViewModel>(await readableController.RunAsync(new CreatorProfileInputModel { Slug = "control", Username = "user", Platform = "archidekt" }));
        Assert.Single(readableCalls);
        Assert.Single(readableStore.Upserts);

        var store = new FakeCreatorProfileSourceStore();
        var suppressionStore = new FakeCreatorSuppressionStore { ReadException = new InvalidOperationException("suppression unavailable") };
        var calls = new List<string>();
        var logger = new LevelLogger<CreatorProfileCoordinator>();
        var controller = Build(store, (slug, platform, ct) => { calls.Add("build"); return Task.FromResult(NewBuildResult(slug, platform)); }, suppressionStore: suppressionStore, logger: logger);

        var result = await controller.RunAsync(new CreatorProfileInputModel { Slug = "control", Username = "user", Platform = "archidekt" });

        Assert.Equal("Could not check creator suppression. Try again.", result.ErrorMessage);
        Assert.Equal(LogLevel.Error, Assert.Single(logger.Levels));
        Assert.Equal("Creator suppression check failed for {CreatorSlug}.", Assert.Single(logger.Templates));
        Assert.Empty(calls);
        Assert.Empty(store.Upserts);
    }

    [Fact]
    public async Task Run_SuppressionReadFailure_HidesStoredProfileData()
    {
        var readableStore = new FakeCreatorProfileSourceStore();
        var readableController = Build(readableStore, suppressionStore: new FakeCreatorSuppressionStore());
        Assert.IsType<CreatorProfileViewModel>(await readableController.RunAsync(new CreatorProfileInputModel { Slug = "control", Username = "user", Platform = "archidekt" }));
        Assert.Single(readableStore.Upserts);

        var stored = new CreatorProfileSource { Slug = "suppressed", Platform = "archidekt", ProfileUsername = "stored-user", ProfileUrl = "https://example.test/private", FolderWeights = new Dictionary<int, double>(), UpdatedUtc = DateTimeOffset.UtcNow };
        var store = new FakeCreatorProfileSourceStore(stored);
        var calls = new List<string>();
        var controller = Build(store, (slug, platform, ct) => { calls.Add("build"); return Task.FromResult(NewBuildResult(slug, platform)); }, suppressionStore: new FakeCreatorSuppressionStore { ReadException = new InvalidOperationException("suppression unavailable") });

        var result = await controller.RunAsync(new CreatorProfileInputModel { Slug = "suppressed", Username = "user", Platform = "archidekt" });

        Assert.Equal("Could not check creator suppression. Try again.", result.ErrorMessage);
        Assert.Empty(calls);
        Assert.Empty(store.Upserts);
    }

    [Fact]
    public async Task Run_BuildCanceled_LogsWarningNotError()
    {
        var logger = new LevelLogger<CreatorProfileCoordinator>();
        var coordinator = Build(buildDetailedAsync: (_, _, _) => throw new OperationCanceledException(), logger: logger);
        await coordinator.RunAsync(new CreatorProfileInputModel { Slug = "sample", Username = "user" });
        Assert.Contains(LogLevel.Warning, logger.Levels);
        Assert.DoesNotContain(LogLevel.Error, logger.Levels);
    }

    [Fact]
    public async Task Run_SuppressionReadCanceled_ReturnsCancellationNotice()
    {
        var logger = new LevelLogger<CreatorProfileCoordinator>();
        var controller = Build(suppressionStore: new FakeCreatorSuppressionStore { ReadException = new OperationCanceledException() }, logger: logger);
        var result = await controller.RunAsync(new CreatorProfileInputModel { Slug = "control", Username = "user", Platform = "archidekt" });
        Assert.Equal("Creator suppression check was canceled.", result.ErrorMessage);
        Assert.Equal(LogLevel.Warning, Assert.Single(logger.Levels));
    }

    internal sealed class LevelLogger<T> : ILogger<T>
    {
        public List<LogLevel> Levels { get; } = [];
        public List<string?> Templates { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Levels.Add(logLevel);
            Templates.Add((state as IEnumerable<KeyValuePair<string, object?>>)?.FirstOrDefault(pair => pair.Key == "{OriginalFormat}").Value?.ToString());
        }
    }

    private sealed class FakeTagProgressCache(int[] counts) : ICreatorCardTagCache
    {
        private readonly Queue<int> _counts = new(counts);

        internal int CountCalls { get; private set; }
        internal DateTimeOffset LastCountSinceUtc { get; private set; }

        /// <inheritdoc />
        public Task<int> CountFetchedSinceAsync(DateTimeOffset sinceUtc, CancellationToken cancellationToken = default)
        {
            CountCalls++;
            LastCountSinceUtc = sinceUtc;
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(_counts.Dequeue());
        }

        /// <inheritdoc />
        public Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> GetAsync(
            IReadOnlyCollection<string> cardNames, DateTimeOffset freshSinceUtc, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("Unexpected tag read.");

        /// <inheritdoc />
        public Task SaveAsync(
            string cardName, IReadOnlyList<string> tags, DateTimeOffset fetchedUtc, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("Unexpected tag save.");
    }

    internal static CreatorProfileCoordinator Build(
        ICreatorProfileSourceStore? store = null,
        Func<string, string, CancellationToken, Task<MeasuredStyleBuildResult>>? buildDetailedAsync = null,
        TimeProvider? timeProvider = null,
        TimeSpan? runTimeout = null,
        ICreatorSuppressionStore? suppressionStore = null,
        ICreatorSuppressionGate? suppressionGate = null,
        ILogger<CreatorProfileCoordinator>? logger = null,
        Func<string, string, CancellationToken, Task<MeasuredStyleBuildResult>>? measureFromCacheAsync = null,
        ICreatorDeckCurationStore? curationStore = null,
        ICreatorCardTagCache? cardTagCache = null)
    {
        return new CreatorProfileCoordinator(
            store ?? new FakeCreatorProfileSourceStore(),
            buildDetailedAsync ?? ((slug, platform, ct) => Task.FromResult(NewBuildResult(slug, platform))),
            timeProvider ?? new FakeSuppressionTimeProvider(new DateTimeOffset(2026, 9, 9, 12, 0, 0, TimeSpan.Zero)),
            logger ?? NullLogger<CreatorProfileCoordinator>.Instance,
            runTimeout,
            suppressionGate ?? new FakeCreatorSuppressionGate(suppressionStore ?? new FakeCreatorSuppressionStore()),
            measureFromCacheAsync ?? ((slug, platform, ct) => Task.FromResult(NewBuildResult(slug, platform))),
            curationStore ?? new CreatorDeckCacheStore(Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.sqlite")),
            (_, _, _) => throw new InvalidOperationException("Unexpected manual deck import."),
            cardTagCache);
    }

    private static CreatorStyleProfile NewProfile(string slug, string platform) =>
        new()
        {
            Slug = slug,
            Platform = platform,
            MinDecks = 7,
            InsufficientSample = false,
            MeasuredMetrics =
            [
                new MeasuredMetric
                {
                    Metric = "category_ratio:ramp",
                    Value = 12.3456,
                    NumDecks = 7,
                },
            ],
            UpdatedUtc = new DateTimeOffset(2026, 9, 9, 12, 0, 0, TimeSpan.Zero),
        };

    private static IReadOnlyList<CreatorDeckSample> NewSamples() =>
    [
        new CreatorDeckSample
        {
            DeckId = "deck-1",
            CardCount = 100,
            FolderName = "Brew Box",
            ConfidenceMarker = "ok",
            Entries =
            [
                NewEntry("Sol Ring", "mainboard"),
                NewEntry("Arcane Signet", "mainboard"),
                NewEntry("Atraxa, Praetors' Voice", "commander"),
            ],
        },
        new CreatorDeckSample
        {
            DeckId = "deck-2",
            CardCount = 100,
            FolderName = "League",
            ConfidenceMarker = "ok",
            Entries =
            [
                NewEntry("Sol Ring", "mainboard"),
                NewEntry("Arcane Signet", "mainboard"),
                NewEntry("Derevi, Empyrial Tactician", "commander"),
            ],
        },
    ];

    private static DeckEntry NewEntry(string name, string board) =>
        new()
        {
            Name = name,
            NormalizedName = name.ToLowerInvariant(),
            Quantity = 1,
            Board = board,
        };

    internal static MeasuredStyleBuildResult NewBuildResult(string slug, string platform, CreatorStyleProfile? profile = null) =>
        new()
        {
            Profile = profile ?? NewProfile(slug, platform),
            Samples = NewSamples(),
            CardCategories = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["Sol Ring"] = ["Ramp"],
                ["Arcane Signet"] = ["Ramp"],
                ["Atraxa, Praetors' Voice"] = ["Commander"],
                ["Derevi, Empyrial Tactician"] = ["Commander"],
            },
            Baseline = new GlobalCategoryBaseline
            {
                TotalDecks = 10,
                DecksWithCategory = new Dictionary<string, int>(),
                DecksWithCategoryPair = new Dictionary<string, int>(),
            },
        };
}
