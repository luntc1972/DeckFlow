using DeckFlow.Core.Content;
using DeckFlow.Studio.Services;
using DeckFlow.Studio.Tests.ViewModels;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DeckFlow.Studio.Tests;

public sealed class CreatorProfileLinkServiceTests
{
    /// <summary>Verifies that link metadata includes the primary and secondary accounts.</summary>
    [Fact]
    public async Task GetLinksAsync_TwoAccounts_ReturnsBoth()
    {
        var sources = new FakeCreatorProfileSourceStore();
        sources.Sources["alice"] = new CreatorProfileSource
        {
            Slug = "alice",
            Platform = "archidekt",
            ProfileUsername = "alice",
            UpdatedUtc = DateTimeOffset.UnixEpoch,
        };
        await sources.AddAccountAsync(new CreatorProfileAccount
        {
            Slug = "alice",
            Platform = "moxfield",
            Username = "alice2",
            AddedUtc = DateTimeOffset.UnixEpoch,
        });
        var service = new CreatorProfileLinkService(sources, new CreatorStyleTestStore(), NullLogger<CreatorProfileLinkService>.Instance);

        var link = Assert.Single(await service.GetLinksAsync(["alice"])).Value;

        Assert.True(link.HasSavedSource);
        Assert.Equal("archidekt", link.Platform);
        Assert.Equal("alice", link.Username);
        Assert.Collection(link.Accounts,
            primary =>
            {
                Assert.Equal("archidekt", primary.Platform);
                Assert.Equal("alice", primary.Username);
                Assert.True(primary.IsPrimary);
            },
            secondary =>
            {
                Assert.Equal("moxfield", secondary.Platform);
                Assert.Equal("alice2", secondary.Username);
                Assert.False(secondary.IsPrimary);
            });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task GetLinksAsync_JoinsNormalizedSlugsAndDeduplicates(bool saved, bool measured)
    {
        var sources = new FakeCreatorProfileSourceStore();
        var timestamp = DateTimeOffset.Parse("2026-12-10T12:00:00Z", System.Globalization.CultureInfo.InvariantCulture);
        if (saved)
        {
            sources.Sources["sample"] = new CreatorProfileSource
            {
                Slug = "sample",
                Platform = "moxfield",
                ProfileUsername = "user",
                UpdatedUtc = timestamp,
                LastCrawledUtc = timestamp,
            };
        }

        var profileReads = 0;
        var profiles = new CreatorStyleTestStore
        {
            Load = _ =>
            {
                profileReads++;
                return Task.FromResult<IReadOnlyList<CreatorStyleProfileSummary>>(measured
                    ? [new CreatorStyleProfileSummary
                    {
                        Slug = "sample", Platform = "moxfield", MinDecks = 10, UpdatedUtc = timestamp, InsufficientSample = true,
                    }]
                    : []);
            },
        };
        var service = new CreatorProfileLinkService(sources, profiles, NullLogger<CreatorProfileLinkService>.Instance);

        var result = await service.GetLinksAsync([" SAMPLE ", "sample", "Sample"]);

        var link = Assert.Single(result).Value;
        Assert.Same(link, result["SAMPLE"]);
        Assert.Equal("sample", Assert.Single(sources.Reads));
        Assert.Equal(1, profileReads);
        Assert.Equal(saved ? "moxfield" : null, link.Platform);
        Assert.Equal(saved ? "user" : null, link.Username);
        Assert.Equal(saved ? timestamp : (DateTimeOffset?)null, link.LastCrawledUtc);
        Assert.Equal(measured ? timestamp : (DateTimeOffset?)null, link.MeasuredUtc);
        Assert.Equal(measured, link.InsufficientSample);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task GetLinksAsync_EitherStoreFailure_ReturnsEmptyAndWarnsUnlessCancelled(bool sourceFails, bool cancelled)
    {
        var sources = new FakeCreatorProfileSourceStore();
        var profiles = new CreatorStyleTestStore();
        Exception failure = cancelled ? new OperationCanceledException() : new InvalidOperationException("unavailable");
        if (sourceFails)
        {
            sources.ReadException = failure;
        }
        else
        {
            profiles = new CreatorStyleTestStore
            {
                Load = _ => throw failure,
            };
        }

        var logger = new CreatorProfileCoordinatorTests.LevelLogger<CreatorProfileLinkService>();
        var service = new CreatorProfileLinkService(sources, profiles, logger);

        Assert.Empty(await service.GetLinksAsync(["sample"]));
        Assert.Equal(cancelled ? Array.Empty<LogLevel>() : new[] { LogLevel.Warning }, logger.Levels);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GetSourceAsync_NormalizesAndDegradesWithWarningOnlyForFailure(bool cancelled)
    {
        var sources = new FakeCreatorProfileSourceStore
        {
            ReadException = cancelled ? new OperationCanceledException() : new InvalidOperationException("unavailable"),
        };
        var logger = new CreatorProfileCoordinatorTests.LevelLogger<CreatorProfileLinkService>();
        var service = new CreatorProfileLinkService(sources, new CreatorStyleTestStore(), logger);

        Assert.Null(await service.GetSourceAsync(" SAMPLE "));
        Assert.Equal("sample", Assert.Single(sources.Reads));
        Assert.Equal(cancelled ? Array.Empty<LogLevel>() : new[] { LogLevel.Warning }, logger.Levels);
    }

    /// <summary>Verifies that an accounts lookup failure logs a sanitized slug.</summary>
    [Fact]
    public async Task GetAccountsAsync_StoreFailsWithControlCharactersInSlug_LogsSanitizedSlug()
    {
        const string slug = "sam\r\n\u001Bple";
        var sources = new FakeCreatorProfileSourceStore { AccountReadException = new InvalidOperationException("unavailable") };
        var logger = new FakeLogger<CreatorProfileLinkService>();
        var service = new CreatorProfileLinkService(sources, new CreatorStyleTestStore(), logger);

        Assert.Empty(await service.GetAccountsAsync(slug, CancellationToken.None));

        var warning = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, warning.Level);
        Assert.Equal("Could not load creator profile accounts for sample", warning.Message);
    }

    /// <summary>Checks that a source lookup failure sanitizes the warning without changing the lookup.</summary>
    [Fact]
    public async Task GetSourceAsync_StoreFailsWithControlCharactersInSlug_LogsSanitizedSlug()
    {
        const string slug = "Sam\r\n\u001Bple";
        var sources = new FakeCreatorProfileSourceStore { ReadException = new InvalidOperationException("unavailable") };
        var logger = new FakeLogger<CreatorProfileLinkService>();
        var service = new CreatorProfileLinkService(sources, new CreatorStyleTestStore(), logger);

        Assert.Null(await service.GetSourceAsync(slug));

        Assert.Equal("sam\r\n\u001Bple", Assert.Single(sources.Reads));
        var warning = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, warning.Level);
        Assert.Equal("Could not load creator profile source for Sample", warning.Message);
    }
}
