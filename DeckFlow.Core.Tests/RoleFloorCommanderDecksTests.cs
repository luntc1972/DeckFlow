using DeckFlow.CLI;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Manabase;
using DeckFlow.Core.Models;
using DeckFlow.Core.Normalization;
using DeckFlow.Web.Services.CutLab;
using Microsoft.Data.Sqlite;
using Xunit;
using static DeckFlow.Core.Tests.RoleFloorBulkFile;

namespace DeckFlow.Core.Tests;

public sealed class RoleFloorCommanderDecksTests : IDisposable
{
    private const string Commander = "Test Commander";
    private const string Piece = "Test Combo Piece";

    private readonly string _directory = Directory.CreateTempSubdirectory().FullName;
    private readonly CategoryKnowledgeRepository _repository;

    public RoleFloorCommanderDecksTests()
    {
        _repository = new CategoryKnowledgeRepository(Path.Combine(_directory, "category-knowledge.db"));
    }

    [Fact]
    public async Task LoadAsync_ExcludesDecksWithoutMainboardCards()
    {
        await SeedDeckAsync("complete", Entry(Piece, "mainboard"), Entry(Commander, "commander"));
        await SeedDeckAsync("commander-only", Entry(Commander, "commander"));

        var decks = await RoleFloorCommanderDecks.LoadAsync(_repository, Commander);

        var deck = Assert.Single(decks).Value;
        Assert.Equal(Piece, Assert.Single(deck.Mainboard));
    }

    [Fact]
    public async Task CountRepresentativeDecks_CountsCommanderRoleAndWinningCombo()
    {
        await SeedDeckAsync("complete", Entry(Piece, "mainboard"), Entry(Commander, "commander"));
        var decks = await RoleFloorCommanderDecks.LoadAsync(_repository, Commander);
        var commander = new ScryfallCardData
        {
            Name = Commander,
            TypeLine = "Legendary Creature",
            OracleText = "Whenever you cast a spell, you draw a card."
        };
        using var bulkFile = new RoleFloorBulkFile();
        var index = await bulkFile.LoadAsync([Variant("win", [Use(Piece), Use(Commander, mustBeCommander: true)])]);
        var analysis = new RoleFloorCommanderDecks(
            new Dictionary<string, ScryfallCardData> { [Commander] = commander },
            new Dictionary<string, IReadOnlyList<string>>(),
            ManabaseMode.Cedh, index, [CutLabRoleKeys.Draw, CutLabRoleKeys.Wincons]);
        var roleCounts = new Dictionary<long, IReadOnlyDictionary<string, int>>();

        analysis.CountRepresentativeDecks(decks, roleCounts);

        var counts = Assert.Single(roleCounts).Value;
        Assert.Equal(1, counts[CutLabRoleKeys.Draw]);
        Assert.Equal(2, counts[CutLabRoleKeys.Wincons]);
    }

    [Fact]
    public async Task CountRepresentativeDecks_UsesCommunityTagsAndFrontOracleText()
    {
        const string taggedCard = "Tagged Thopter";
        const string maker = "Rosie Cotton";
        const string enabler = "The Cabbage Merchant";
        var cards = new Dictionary<string, ScryfallCardData>
        {
            [taggedCard] = new() { Name = taggedCard, TypeLine = "Artifact Creature — Thopter", OracleText = "Flying" },
            [maker] = new()
            {
                Name = maker,
                TypeLine = "Legendary Creature",
                OracleText = "When Rosie Cotton enters, create a Food token."
            },
            [enabler] = new()
            {
                Name = enabler,
                TypeLine = "Legendary Creature",
                OracleText = "Tap two untapped Foods you control: Add one mana of any color."
            }
        };
        var categories = new Dictionary<string, IReadOnlyList<string>>(CutLabCardNames.Comparer)
        {
            [CutLabCardNames.Normalize(taggedCard)] = ["Removal"]
        };
        using var bulkFile = new RoleFloorBulkFile();
        var index = await bulkFile.LoadAsync([Variant("win", [Use(Piece), Use(Commander)])]);
        var analysis = new RoleFloorCommanderDecks(
            cards, categories, ManabaseMode.Cedh, index, [CutLabRoleKeys.InteractionTargeted, CutLabRoleKeys.Ramp]);
        var decks = new Dictionary<long, RoleFloorDeckMembership>
        {
            [1] = new([taggedCard, maker], [enabler])
        };
        var roleCounts = new Dictionary<long, IReadOnlyDictionary<string, int>>();

        analysis.CountRepresentativeDecks(decks, roleCounts);

        var counts = Assert.Single(roleCounts).Value;
        Assert.Equal(1, counts[CutLabRoleKeys.InteractionTargeted]);
        // The enabler has a base ramp role; the Food maker gains ramp through its oracle text.
        Assert.Equal(2, counts[CutLabRoleKeys.Ramp]);
    }

    [Fact]
    public void DeduplicateDecks_KeepsLowestIdPerHashAndAllNullHashes()
    {
        var membership = new RoleFloorDeckMembership([Piece], [Commander]);
        var decks = new Dictionary<long, RoleFloorDeckMembership>
        {
            [4] = membership,
            [1] = membership,
            [2] = membership,
            [3] = membership,
            [5] = membership
        };
        var hashes = new Dictionary<long, string?> { [4] = "same", [1] = "same", [2] = null, [3] = null };

        var representatives = RoleFloorCommanderDecks.DeduplicateDecks(decks, hashes);

        Assert.Equal(new long[] { 1, 2, 3, 5 }, representatives.Keys.Order());
    }

    private async Task SeedDeckAsync(string deckId, params DeckEntry[] entries)
    {
        await _repository.AddDeckIdsAsync([deckId]);
        await _repository.MarkDeckProcessedAsync(deckId, Commander);
        await DeckCategoryCacheWriter.ReplaceDeckEntriesAsync(_repository, $"archidekt_live:{deckId}", entries);
    }

    private static DeckEntry Entry(string name, string board) => new()
    {
        Name = name,
        NormalizedName = CardNormalizer.Normalize(name),
        Quantity = 1,
        Board = board,
        CategoryLabels = ["Ramp"]
    };

    public void Dispose()
    {
        using var connection = new SqliteConnection($"Data Source={Path.Combine(_directory, "category-knowledge.db")}");
        SqliteConnection.ClearPool(connection);
        Directory.Delete(_directory, recursive: true);
    }
}
