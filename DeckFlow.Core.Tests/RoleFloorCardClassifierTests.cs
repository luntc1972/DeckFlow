using DeckFlow.CLI;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Manabase;
using DeckFlow.Core.Models;
using DeckFlow.Core.Normalization;
using DeckFlow.Web.Services.CutLab;
using Microsoft.Data.Sqlite;
using Xunit;

namespace DeckFlow.Core.Tests;

public sealed class RoleFloorCardClassifierTests : IDisposable
{
    private const string TaggedCardName = "Pilgrim's Eye";
    private readonly string _tempDirectory = Path.Combine(Path.GetTempPath(), "DeckFlow.Tests", Guid.NewGuid().ToString("N"));
    private readonly CategoryKnowledgeRepository _repository;

    public RoleFloorCardClassifierTests()
    {
        Directory.CreateDirectory(_tempDirectory);
        _repository = new CategoryKnowledgeRepository(Path.Combine(_tempDirectory, "category-knowledge.db"));
    }

    [Fact]
    public async Task LoadCategoriesAsync_TaggedCard_ReturnsCutLabMeaningfulTags()
    {
        string[] names = [TaggedCardName];
        await SeedRemovalTagsAsync(names);

        var expected = await _repository.GetCategoriesForNamesAsync(names, CategoryLookupOptions.CutLabMeaningful);
        AssertRemovalTag(expected[TaggedCardName]);

        var actual = await RoleFloorCardClassifier.LoadCategoriesAsync(_repository, names);

        Assert.Single(actual);
        Assert.Equal((IEnumerable<string>)expected[TaggedCardName], actual[CutLabCardNames.Normalize(TaggedCardName)]);
    }

    [Fact]
    public async Task Classify_CardTaggedRemovalWithoutRemovalText_AssignsTargetedInteraction()
    {
        string[] names = [TaggedCardName];
        await SeedRemovalTagsAsync(names);
        var card = new ScryfallCardData { Name = TaggedCardName, TypeLine = "Artifact Creature — Thopter", OracleText = "Flying" };

        var textOnlyRoles = RoleFloorCardClassifier.Classify(
            card.Name, card, new Dictionary<string, IReadOnlyList<string>>(), ManabaseMode.Cedh);
        Assert.DoesNotContain(CutLabRoleKeys.InteractionTargeted, textOnlyRoles);

        var categories = await RoleFloorCardClassifier.LoadCategoriesAsync(_repository, names);
        var roles = RoleFloorCardClassifier.Classify(card.Name, card, categories, ManabaseMode.Cedh);

        Assert.Contains(CutLabRoleKeys.InteractionTargeted, roles);
    }

    [Fact]
    public async Task Classify_CardNameWithDifferentCaseOrPunctuation_FindsTags()
    {
        var lookupName = CutLabCardNames.Normalize(TaggedCardName);
        Assert.False(string.Equals(TaggedCardName, lookupName, StringComparison.OrdinalIgnoreCase));
        await SeedRemovalTagsAsync([TaggedCardName]);
        var categories = await RoleFloorCardClassifier.LoadCategoriesAsync(_repository, [TaggedCardName]);
        AssertRemovalTag(categories[lookupName]);
        var card = new ScryfallCardData { Name = TaggedCardName.ToUpperInvariant(), TypeLine = "Artifact Creature — Thopter", OracleText = "Flying" };

        var roles = RoleFloorCardClassifier.Classify(card.Name, card, categories, ManabaseMode.Cedh);

        Assert.Contains(CutLabRoleKeys.InteractionTargeted, roles);
    }

    [Fact]
    public void Classify_UntaggedCard_MatchesTextOnlyRoles()
    {
        var card = new ScryfallCardData
        {
            Name = "Murder",
            TypeLine = "Instant",
            OracleText = "Destroy target creature."
        };
        var fact = ScryfallCardFactMapper.ToCardFact(card, quantity: 1, isCommander: false);
        var expected = CutLabRoleAssigner.AssignRoles(fact, [], ManabaseMode.Cedh);
        Assert.Contains(CutLabRoleKeys.InteractionTargeted, expected);

        var actual = RoleFloorCardClassifier.Classify(
            card.Name, card, new Dictionary<string, IReadOnlyList<string>>(), ManabaseMode.Cedh);

        Assert.Equal((IEnumerable<string>)expected, actual);
    }

    [Fact]
    public async Task LoadCategoriesAsync_MoreNamesThanOneBatch_ReturnsTagsFromEveryBatch()
    {
        const string lastCardName = "Ornithopter";
        await SeedRemovalTagsAsync([TaggedCardName, lastCardName]);
        string[] names = [TaggedCardName, .. Enumerable.Range(1, 2_000).Select(i => $"Unseeded card {i}"), lastCardName];

        var categories = await RoleFloorCardClassifier.LoadCategoriesAsync(_repository, names);

        AssertRemovalTag(categories[CutLabCardNames.Normalize(TaggedCardName)]);
        AssertRemovalTag(categories[CutLabCardNames.Normalize(lastCardName)]);
    }

    [Fact]
    public async Task LoadCategoriesAsync_ExcludesTagBelowCutLabMeaningfulObservationShare()
    {
        const string rareTag = "Protection";
        // Five Protection observations clear the repository floor and represent five of forty-five tag observations.
        await SeedRemovalTagsAsync([TaggedCardName], deckCount: 35);
        var rareTagDeckIds = Enumerable.Range(1, 5).Select(i => $"rare-tag-deck-{i}").ToArray();
        await _repository.AddDeckIdsAsync(rareTagDeckIds);
        foreach (string deckId in rareTagDeckIds)
        {
            await _repository.MarkDeckProcessedAsync(deckId, "Kinnan, Bonder Prodigy");
            await DeckCategoryCacheWriter.ReplaceDeckEntriesAsync(_repository, $"archidekt_live:{deckId}",
            [
                new DeckEntry
                {
                    Name = TaggedCardName,
                    NormalizedName = CardNormalizer.Normalize(TaggedCardName),
                    Quantity = 1,
                    Board = "mainboard",
                    CategoryLabels = ["Removal", rareTag]
                }
            ]);
        }

        var unfiltered = await _repository.GetCategoriesForNamesAsync([TaggedCardName]);
        Assert.Contains(rareTag, unfiltered[TaggedCardName]);

        var meaningful = await RoleFloorCardClassifier.LoadCategoriesAsync(_repository, [TaggedCardName]);
        var tags = meaningful[CutLabCardNames.Normalize(TaggedCardName)];
        AssertRemovalTag(tags);
        Assert.DoesNotContain(rareTag, tags);
    }

    [Fact]
    public async Task LoadCategoriesAsync_PropagatesLookupFailure()
    {
        var invalidDatabase = Path.Combine(_tempDirectory, "invalid.db");
        await File.WriteAllTextAsync(invalidDatabase, "This is not a SQLite database.");
        var repository = new CategoryKnowledgeRepository(invalidDatabase);
        using var connection = new SqliteConnection($"Data Source={invalidDatabase}");
        try
        {
            await Assert.ThrowsAsync<SqliteException>(
                () => RoleFloorCardClassifier.LoadCategoriesAsync(repository, [TaggedCardName]));
        }
        finally
        {
            SqliteConnection.ClearPool(connection);
        }
    }

    [Fact]
    public async Task LoadCategoriesAsync_AllCardsWithoutTagsThrows()
    {
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => RoleFloorCardClassifier.LoadCategoriesAsync(_repository, [TaggedCardName]));
        Assert.Equal("Community tag lookup returned no tags for any card.", exception.Message);
    }

    private async Task SeedRemovalTagsAsync(IReadOnlyList<string> cardNames, int deckCount = 5)
    {
        var deckIds = Enumerable.Range(1, deckCount).Select(i => $"deck-{i}").ToArray();
        var entries = cardNames.Select(name => new DeckEntry
        {
            Name = name,
            NormalizedName = CardNormalizer.Normalize(name),
            Quantity = 1,
            Board = "mainboard",
            CategoryLabels = ["Removal"]
        }).ToArray();

        await _repository.AddDeckIdsAsync(deckIds);
        foreach (var deckId in deckIds)
        {
            await _repository.MarkDeckProcessedAsync(deckId, "Kinnan, Bonder Prodigy");
            await DeckCategoryCacheWriter.ReplaceDeckEntriesAsync(_repository, $"archidekt_live:{deckId}", entries);
        }
    }

    private static void AssertRemovalTag(IReadOnlyList<string> tags)
    {
        Assert.Contains(tags, tag => string.Equals(tag, "Removal", StringComparison.OrdinalIgnoreCase));
    }

    public void Dispose()
    {
        using var connection = new SqliteConnection($"Data Source={Path.Combine(_tempDirectory, "category-knowledge.db")}");
        SqliteConnection.ClearPool(connection);
        Directory.Delete(_tempDirectory, recursive: true);
    }
}
