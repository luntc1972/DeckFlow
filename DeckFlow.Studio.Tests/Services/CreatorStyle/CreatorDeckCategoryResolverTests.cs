using DeckFlow.Core.Content;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Knowledge.MeasuredStyleExtraction;
using DeckFlow.Core.Models;
using DeckFlow.Web.Services;
using DeckFlow.Studio.Services.CreatorStyle;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;
using Xunit;

namespace DeckFlow.Studio.Tests.Services.CreatorStyle;

public sealed class CreatorDeckCategoryResolverTests
{
    /// <summary>Verifies that a distinct missing name reaches the tag lookup once.</summary>
    [Fact]
    public async Task ResolveAsync_DuplicateMissingName_LooksUpTagsOnce()
    {
        using var fixture = new ResolverFixture();
        var tagger = new FakeTaggerLookupService(_ => ["ramp"]);
        var resolver = new CreatorDeckCategoryResolver(fixture.Repository, tagger);

        var result = await resolver.ResolveAsync(CreateSamples("New Card", "new card"));

        Assert.Equal(["New Card"], tagger.Requests);
        Assert.Equal(["ramp"], result["New Card"]);
    }

    /// <summary>Verifies that an empty Tagger response is eligible for a later retry.</summary>
    [Fact]
    public async Task ResolveAsync_EmptyTaggerResponse_IsLookedUpAgain()
    {
        using var fixture = new ResolverFixture();
        var tagger = new FakeTaggerLookupService(_ => []);
        var resolver = new CreatorDeckCategoryResolver(fixture.Repository, tagger);
        var samples = CreateSamples("Untagged Card");

        var result = await resolver.ResolveAsync(samples);
        await resolver.ResolveAsync(samples);

        Assert.Empty(result["Untagged Card"]);
        Assert.Equal(["Untagged Card", "Untagged Card"], tagger.Requests);
    }

    /// <summary>Verifies that only names without harvested categories reach the tag lookup.</summary>
    [Fact]
    public async Task ResolveAsync_RepositoryHit_ExcludesNameFromTagLookup()
    {
        using var fixture = new ResolverFixture();
        await fixture.Repository.PersistObservedCategoriesAsync("fixture-categories", "Known Card", ["draw"]);
        var tagger = new FakeTaggerLookupService(_ => ["ramp"]);
        var resolver = new CreatorDeckCategoryResolver(fixture.Repository, tagger);

        var result = await resolver.ResolveAsync(CreateSamples("Known Card", "New Card"));

        Assert.Equal(["New Card"], tagger.Requests);
        Assert.Equal(["draw"], result["Known Card"]);
        Assert.Equal(["ramp"], result["New Card"]);
    }

    /// <summary>Verifies that deck labels and inferred roles bypass the tag lookup.</summary>
    [Fact]
    public async Task ResolveAsync_LabelMode_LooksUpOnlyUnresolvedCard()
    {
        using var fixture = new ResolverFixture();
        var labeled = CreateEntry("Labeled Card") with { CategoryLabels = ["Ramp"] };
        var inferred = CreateEntry("Inferred Card");
        var taggerMiss = CreateEntry("Uncached Card");
        string[] deckIds = ["810", "811", "812", "813", "814"];
        await fixture.Repository.AddDeckIdsAsync(deckIds);
        foreach (var deckId in deckIds)
        {
            await DeckCategoryCacheWriter.ReplaceDeckEntriesAsync(
                fixture.Repository, $"archidekt_live:{deckId}", [inferred with { CategoryLabels = ["Card Draw"] }]);
            await fixture.Repository.MarkDeckProcessedAsync(deckId, "Test Commander");
        }

        var tagger = new FakeTaggerLookupService(_ => ["Tokens"]);
        var resolver = new CreatorDeckCategoryResolver(
            fixture.Repository, tagger,
            options: Options.Create(new CreatorStyleOptions { UseDeckCategoryLabels = true }));
        var sample = new CreatorDeckSample
        {
            DeckId = "deck-1",
            Entries = [labeled, inferred, taggerMiss],
            CardCount = 3,
            ConfidenceMarker = "test"
        };

        var result = await resolver.ResolveAsync([sample]);

        Assert.Equal([taggerMiss.Name], tagger.Requests);
        var counts = CategoryCounter.CountPerDeck(sample, result);
        Assert.Equal(3, counts.Count);
        Assert.Equal(1, counts["ramp"]);
        Assert.Equal(1, counts["draw"]);
        Assert.Equal(1, counts["tokens"]);
    }

    private static CreatorDeckSample[] CreateSamples(params string[] cardNames)
        =>
        [
            new CreatorDeckSample
            {
                DeckId = "deck-1",
                Entries = cardNames.Select(CreateEntry).ToArray(),
                CardCount = cardNames.Length,
                ConfidenceMarker = "test"
            }
        ];

    private sealed class ResolverFixture : IDisposable
    {
        private readonly string _directory = Path.Combine(Path.GetTempPath(), "deckflow-category-resolver-tests", Guid.NewGuid().ToString("N"));
        private string KnowledgePath => Path.Combine(_directory, "knowledge.db");

        internal CategoryKnowledgeRepository Repository { get; }

        internal ResolverFixture()
        {
            Directory.CreateDirectory(_directory);
            Repository = new CategoryKnowledgeRepository(KnowledgePath);
        }

        /// <inheritdoc />
        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(_directory, recursive: true);
        }
    }

    private sealed class FakeTaggerLookupService(Func<string, IReadOnlyList<string>> lookup) : IScryfallTaggerLookupService
    {
        internal List<string> Requests { get; } = [];

        /// <inheritdoc />
        public Task<IReadOnlyList<string>> LookupOracleTagsAsync(
            string cardName, CancellationToken cancellationToken = default)
        {
            Requests.Add(cardName);
            return Task.FromResult(lookup(cardName));
        }
    }

    private static DeckEntry CreateEntry(string name)
        => new()
        {
            Name = name,
            NormalizedName = name.ToLowerInvariant(),
            Quantity = 1,
            Board = "mainboard"
        };
}
