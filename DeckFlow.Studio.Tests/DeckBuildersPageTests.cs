using Bunit;
using DeckFlow.Core.Content;
using DeckFlow.Studio.Pages;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DeckFlow.Studio.Tests;

/// <summary>Verifies the Studio deck builders list.</summary>
public sealed class DeckBuildersPageTests : BunitContext
{
    private static readonly DateTimeOffset UpdatedUtc = new(2026, 12, 11, 20, 0, 0, TimeSpan.Zero);

    /// <summary>Lists a saved builder without a YouTube creator and falls back to the slug.</summary>
    [Fact]
    public void DeckBuilders_ListsBuilderWithoutYouTubeCreator()
    {
        // Why: Register only builder and cache stores so this page cannot rely on a YouTube creator.
        RegisterStores(new FakeCreatorProfileSourceStore(CreateSource("standalone")));

        var page = Render<DeckBuilders>();

        var row = page.Find("tbody tr");
        var link = row.QuerySelector("a")!;
        Assert.Equal("standalone", link.TextContent);
        Assert.Equal("creator-profile?slug=standalone", link.GetAttribute("href"));
        Assert.Equal("0", row.QuerySelector("td:nth-child(3)")!.TextContent);
        Assert.Equal("never", row.QuerySelector("td:nth-child(4)")!.TextContent);
    }

    /// <summary>Displays the saved name, both accounts, the builder's cached deck count, and its latest crawl.</summary>
    [Fact]
    public async Task DeckBuilders_ShowsDisplayNameAccountsAndDeckCount()
    {
        var source = CreateSource("standalone") with { DisplayName = "Standalone Builder" };
        var sources = new FakeCreatorProfileSourceStore(source);
        await sources.AddAccountAsync(new CreatorProfileAccount
        {
            Slug = source.Slug,
            Platform = "moxfield",
            Username = "second-account",
            AddedUtc = UpdatedUtc,
            LastCrawledUtc = UpdatedUtc
        });
        RegisterStores(sources, CreateDeck(source.Slug, "deck-1"), CreateDeck(source.Slug, "deck-2"), CreateDeck("other", "deck-3"));

        var page = Render<DeckBuilders>();

        Assert.Equal(new[] { "Name", "Accounts", "Decks", "Last crawled" }, page.FindAll("thead th").Select(cell => cell.TextContent));
        Assert.Equal("Standalone Builder", page.Find("tbody a").TextContent);
        Assert.Equal("archidekt: first-account, moxfield: second-account", page.Find("tbody td:nth-child(2)").TextContent);
        Assert.Equal("2", page.Find("tbody td:nth-child(3)").TextContent);
        Assert.Equal("2026-12-11 20:00:00 UTC", page.Find("tbody td:nth-child(4)").TextContent);
    }

    /// <summary>Shows the empty-state prompt with a link to Creator Profile.</summary>
    [Fact]
    public void DeckBuilders_Empty_RendersEmptyState()
    {
        RegisterStores(new FakeCreatorProfileSourceStore());

        var page = Render<DeckBuilders>();

        var prompt = page.Find("p");
        Assert.Equal("No deck builders yet. Run a profile to add one.", prompt.TextContent);
        Assert.Equal("creator-profile", prompt.QuerySelector("a")!.GetAttribute("href"));
        Assert.Empty(page.FindAll("table"));
    }

    /// <summary>Preserves the slug as a single query parameter when it contains reserved characters.</summary>
    [Fact]
    public void DeckBuilders_SlugWithReservedCharacter_LinkIsEncoded()
    {
        RegisterStores(new FakeCreatorProfileSourceStore(CreateSource("cards&names+#?")));

        var page = Render<DeckBuilders>();

        Assert.Equal("creator-profile?slug=cards%26names%2B%23%3F", page.Find("tbody a").GetAttribute("href"));
    }

    private void RegisterStores(FakeCreatorProfileSourceStore sources, params CreatorDeckCacheEntry[] decks)
    {
        Services.AddLogging();
        Services.AddSingleton<ICreatorProfileSourceStore>(sources);
        Services.AddSingleton<ICreatorDeckCacheStore>(new FakeDeckCacheStore(decks));
    }

    private static CreatorProfileSource CreateSource(string slug) => new()
    {
        Slug = slug,
        Platform = "archidekt",
        ProfileUsername = "first-account",
        UpdatedUtc = UpdatedUtc
    };

    private static CreatorDeckCacheEntry CreateDeck(string slug, string deckId) => new()
    {
        CreatorSlug = slug,
        DeckId = deckId,
        ContentHash = "hash",
        Size = 0,
        ConfidenceMarker = "test",
        Entries = [],
        CachedUtc = UpdatedUtc
    };

    private sealed class FakeDeckCacheStore(IReadOnlyList<CreatorDeckCacheEntry> decks) : ICreatorDeckCacheStore
    {
        Task<IReadOnlyDictionary<string, int>> ICreatorDeckCacheStore.CountByCreatorAsync(CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyDictionary<string, int>>(
                decks.GroupBy(deck => deck.CreatorSlug, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal));

        Task<IReadOnlyList<CreatorDeckCacheEntry>> ICreatorDeckCacheStore.GetByCreatorAsync(string creatorSlug, CancellationToken cancellationToken)
        {
            return Task.FromResult<IReadOnlyList<CreatorDeckCacheEntry>>(decks.Where(deck => deck.CreatorSlug == creatorSlug).ToArray());
        }

        Task ICreatorDeckCacheStore.EnsureSchemaAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        Task ICreatorDeckCacheStore.UpsertAsync(CreatorDeckCacheEntry entry, CancellationToken cancellationToken) => throw new NotSupportedException();

        Task<string?> ICreatorDeckCacheStore.GetContentHashAsync(string creatorSlug, string deckId, CancellationToken cancellationToken) => throw new NotSupportedException();

        Task<int> ICreatorDeckCacheStore.DeleteExceptAsync(string creatorSlug, IReadOnlyCollection<string> keepDeckIds, CancellationToken cancellationToken) => throw new NotSupportedException();

        Task<IReadOnlyList<CreatorDeckMembership>> ICreatorDeckCacheStore.GetMembershipsAsync(string creatorSlug, CancellationToken cancellationToken) => throw new NotSupportedException();

        Task ICreatorDeckCacheStore.ClaimLegacyRowsAsync(string creatorSlug, string primaryPlatform, string primaryUsername, CancellationToken cancellationToken) => throw new NotSupportedException();

        Task<bool> ICreatorDeckCacheStore.UpsertForAccountAsync(CreatorDeckCacheEntry entry, string accountUsername, CancellationToken cancellationToken) => throw new NotSupportedException();

        Task ICreatorDeckCacheStore.AttributeAsync(string creatorSlug, string platform, string accountUsername, IReadOnlyCollection<string> deckIds, CancellationToken cancellationToken) => throw new NotSupportedException();

        Task<int> ICreatorDeckCacheStore.PruneAccountAsync(string creatorSlug, string platform, string accountUsername, IReadOnlyCollection<string> keepDeckIds, CancellationToken cancellationToken) => throw new NotSupportedException();

        Task<int> ICreatorDeckCacheStore.DeleteByCreatorAsync(CreatorIdentity identity, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
