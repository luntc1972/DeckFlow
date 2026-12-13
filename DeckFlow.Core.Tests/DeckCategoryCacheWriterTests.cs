using Dapper;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Models;
using DeckFlow.Core.Normalization;
using Microsoft.Data.Sqlite;

namespace DeckFlow.Core.Tests;

/// <summary>
/// Tests for the deck-category cache writer that persists harvested category knowledge to a SQLite database.
/// </summary>
public sealed class DeckCategoryCacheWriterTests : IDisposable
{
    private readonly string _databasePath;
    private readonly string _tempDirectory;

    public DeckCategoryCacheWriterTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "DeckFlow.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDirectory);
        _databasePath = Path.Combine(_tempDirectory, "category-knowledge.db");
    }

    [Fact]
    public async Task ReplaceDeckEntriesAsync_ReplacesExistingDeckRows()
    {
        var repository = new CategoryKnowledgeRepository(_databasePath);
        var source = "archidekt_live:123";

        await DeckCategoryCacheWriter.ReplaceDeckEntriesAsync(repository, source, new[]
        {
            CreateEntry("Guardian Project", "Draw")
        });

        await DeckCategoryCacheWriter.ReplaceDeckEntriesAsync(repository, source, new[]
        {
            CreateEntry("Sol Ring", "Ramp")
        });

        var oldCardCategories = await repository.GetCategoriesAsync("Guardian Project");
        var newCardCategories = await repository.GetCategoriesAsync("Sol Ring");
        var oldCardTotals = await repository.GetCardDeckTotalsAsync("Guardian Project");
        var newCardTotals = await repository.GetCardDeckTotalsAsync("Sol Ring");

        Assert.Empty(oldCardCategories);
        Assert.Equal(new[] { "Ramp" }, newCardCategories);
        Assert.Equal(0, oldCardTotals.TotalDeckCount);
        Assert.Equal(1, newCardTotals.TotalDeckCount);
    }

    [Fact]
    public async Task ReplaceDeckEntriesAsync_SkipsTokenEntriesOnEveryBoard()
    {
        var repository = new CategoryKnowledgeRepository(_databasePath);
        DeckEntry[] entries =
        [
            CreateEntry("Goblin", "Tokens") with { Board = "commander", IsNonDeckCard = true },
            CreateEntry("Treasure", "Ramp") with { IsNonDeckCard = true },
            CreateEntry("Soldier", "Tokens") with { Board = "sideboard", IsNonDeckCard = true },
            CreateEntry("Clue", "Draw") with { Board = "maybeboard", IsNonDeckCard = true },
            CreateEntry("Sol Ring", "Ramp"),
        ];

        await DeckCategoryCacheWriter.ReplaceDeckEntriesAsync(repository, "archidekt_live:tokens", entries);

        await using var connection = new SqliteConnection($"Data Source={_databasePath}");
        var observations = await connection.QueryAsync<string>("SELECT card_name FROM card_category_observations;");
        var totals = await connection.QueryAsync<string>("""
            SELECT c.display_name FROM card_deck_totals t JOIN cards c ON c.id = t.card_id;
            """);
        Assert.Equal(new[] { "Sol Ring" }, observations);
        Assert.Equal(new[] { "Sol Ring" }, totals);
    }

    [Fact]
    public async Task ReplaceDeckEntriesAsync_KeepsNonTokenExcludedCategoryCardAsMaybeboard()
    {
        var repository = new CategoryKnowledgeRepository(_databasePath);
        var entry = CreateEntry("Cavern of Souls", "Considering") with { Board = "maybeboard" };

        await DeckCategoryCacheWriter.ReplaceDeckEntriesAsync(repository, "archidekt_live:considering", [entry]);

        await using var connection = new SqliteConnection($"Data Source={_databasePath}");
        var observation = await connection.QuerySingleAsync<(string CardName, string Category, string Board)>(
            "SELECT card_name, category, board FROM card_category_observations;");
        var total = await connection.QuerySingleAsync<(string CardName, string Board)>(
            "SELECT c.display_name, t.board FROM card_deck_totals t JOIN cards c ON c.id = t.card_id;");
        Assert.Equal(("Cavern of Souls", "Considering", "maybeboard"), observation);
        Assert.Equal(("Cavern of Souls", "maybeboard"), total);
    }

    [Fact]
    public async Task ReplaceDeckEntriesAsync_PersistsOnlyCardTypeCategory()
    {
        var repository = new CategoryKnowledgeRepository(_databasePath);

        await DeckCategoryCacheWriter.ReplaceDeckEntriesAsync(repository, "archidekt_live:TESTDECK", new[]
        {
            CreateEntry("Sol Ring", "Artifact")
        });

        var categories = await repository.GetCategoriesAsync("Sol Ring");

        Assert.Equal(new[] { "Artifact" }, categories);
    }

    [Fact]
    public async Task ReplaceDeckEntriesAsync_StructuredLabelsPreserveCommasAndUntaggedPresence()
    {
        var repository = new CategoryKnowledgeRepository(_databasePath);
        var entries = new[]
        {
            CreateEntry("Sol Ring", "Tokens, Copy, Ramp") with { CategoryLabels = ["Tokens, Copy", "Ramp"] },
            CreateEntry("Arcane Signet", "Ramp, Draw"),
            CreateEntry("Island", "Ignored") with { CategoryLabels = [] }
        };

        await DeckCategoryCacheWriter.ReplaceDeckEntriesAsync(repository, "archidekt_live:structured", entries);

        await using var connection = new SqliteConnection($"Data Source={_databasePath}");
        var observations = await connection.QueryAsync<(string CardName, string Category, int Quantity, int DeckCount)>("""
            SELECT card_name, category, count, deck_count
            FROM card_category_observations
            ORDER BY card_name, category;
            """);
        Assert.Equal(new[]
        {
            ("Arcane Signet", "Draw", 1, 1),
            ("Arcane Signet", "Ramp", 1, 1),
            ("Sol Ring", "Ramp", 1, 1),
            ("Sol Ring", "Tokens, Copy", 1, 1)
        }, observations);
        Assert.Equal(1, (await repository.GetCardDeckTotalsAsync("Island")).TotalDeckCount);
    }

    [Fact]
    public void BuildCanonicalBatch_OrdinalSpellingAndQuantityAreIndependentOfTagAndEntryOrder()
    {
        var first = CreateEntry("Sol Ring", "ramp") with { CategoryLabels = ["ramp"], Quantity = 2 };
        var second = CreateEntry("Sol Ring", "Ramp,Ramp,ramp") with { CategoryLabels = ["Ramp", "Ramp", "ramp"], Quantity = 3 };
        var reversedTags = second with { CategoryLabels = ["ramp", "Ramp", "Ramp"] };
        Assert.Equal(("Sol Ring", "Ramp", "mainboard", 3, 1),
            Assert.Single(DeckCategoryCacheWriter.BuildCanonicalBatch([second]).Observations));
        Assert.Equal(DeckCategoryCacheWriter.ComputeCanonicalHash([second]),
            DeckCategoryCacheWriter.ComputeCanonicalHash([reversedTags]));
        Assert.Equal(("Sol Ring", "Ramp", "mainboard", 5, 1),
            Assert.Single(DeckCategoryCacheWriter.BuildCanonicalBatch([first, second]).Observations));
        Assert.Equal(DeckCategoryCacheWriter.ComputeCanonicalHash([first, second]),
            DeckCategoryCacheWriter.ComputeCanonicalHash([reversedTags, first]));
        Assert.Equal(("Sol Ring", "Ramp", "mainboard", 1, 1),
            Assert.Single(DeckCategoryCacheWriter.BuildCanonicalBatch([CreateEntry("Sol Ring", "Ramp,Ramp")]).Observations));
    }

    [Fact]
    public void BuildCanonicalBatch_TrimsStructuredLabelsAndDropsBlanks()
    {
        var legacy = CreateEntry("Sol Ring", " Ramp ");
        var structured = legacy with { CategoryLabels = ["", " Ramp ", " \t"] };

        Assert.Equal(("Sol Ring", "Ramp", "mainboard", 1, 1),
            Assert.Single(DeckCategoryCacheWriter.BuildCanonicalBatch([structured]).Observations));
        Assert.Equal(DeckCategoryCacheWriter.ComputeCanonicalHash([legacy]),
            DeckCategoryCacheWriter.ComputeCanonicalHash([structured]));
    }

    [Fact]
    public void ComputeCanonicalHash_IgnoresTokenEntries()
    {
        var card = CreateEntry("Sol Ring", "Ramp");
        var token = CreateEntry("Treasure", "Ramp") with { IsNonDeckCard = true };

        Assert.Equal(DeckCategoryCacheWriter.ComputeCanonicalHash([card]),
            DeckCategoryCacheWriter.ComputeCanonicalHash([card, token]));
    }

    [Fact]
    public void ComputeCoreFingerprint_UnaffectedByTokenFlag()
    {
        var card = CreateEntry("Sol Ring", "Ramp");
        var token = CreateEntry("Treasure", "Ramp");

        Assert.Equal(DeckCategoryCacheWriter.ComputeCoreFingerprint([card, token]),
            DeckCategoryCacheWriter.ComputeCoreFingerprint([card, token with { IsNonDeckCard = true }]));
    }

    [Fact]
    public void ComputeHashes_LegacyAndStructuredDecksMatchGoldenHashes()
    {
        var entries = new[]
        {
            CreateEntry("Sol Ring", "Ramp"),
            CreateEntry("Arcane Signet", "Ramp"),
            CreateEntry("Rhystic Study", "Draw"),
            CreateEntry("Swords to Plowshares", "Removal"),
            CreateEntry("Island", null) with { Quantity = 10 },
            CreateEntry("Skullclamp", "Draw") with { Board = "sideboard" },
            CreateEntry("Hardened Scales", "Maybeboard") with { Board = "maybeboard" }
        };
        var structured = entries.Select(entry => entry with
        {
            CategoryLabels = entry.Category is { } label ? [label] : []
        }).ToArray();

        foreach (var deck in new[] { entries, structured })
        {
            Assert.Equal("eb24a8f93e8f5f1b7efda1160a80a2f4b99d41ac91fa73bfdfb16c17de857c41",
                DeckCategoryCacheWriter.ComputeCanonicalHash(deck));
            Assert.Equal("174ce429dfdcfa2acc178f1ca782b893315510e742ab2196fc4adc7d86eac21b",
                DeckCategoryCacheWriter.ComputeCoreFingerprint(deck));
        }
    }

    private static DeckEntry CreateEntry(string cardName, string? category) => new()
    {
        Name = cardName,
        NormalizedName = CardNormalizer.Normalize(cardName),
        Quantity = 1,
        Board = "mainboard",
        Category = category
    };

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
