using System.CommandLine;
using System.Text;
using DeckFlow.CLI;
using DeckFlow.CLI.AgentTools;
using DeckFlow.Core.Knowledge;
using Xunit;

namespace DeckFlow.Core.Tests;

public sealed class NonDeckCardListsTests
{
    [Fact]
    public async Task GenerateAsync_FiltersRawNamesAndFindsNormalizedRealCollisions()
    {
        const string json = """
            [
              {"name":"Goblin","layout":"token"},
              {"name":"Role","layout":"flip","type_line":"Token Enchantment — Aura Role"},
              {"name":"Art","layout":"art_series"},
              {"name":"Emblem","layout":"emblem"},
              {"name":"Spirit // Zombie","layout":"double_faced_token","card_faces":[{"name":"Spirit"},{"name":"Zombie"}]},
              {"name":"Treasure","layout":"token"},
              {"name":"Treasure","layout":"front_card","set_type":"memorabilia"},
              {"name":"Souvenir","layout":"front_card","set_type":"memorabilia"},
              {"name":"Llanowar Elves","layout":"token"},
              {"name":"llanowar elves","layout":"normal"},
              {"name":"Dagger","layout":"token"},
              {"name":"Blade // Dagger","layout":"transform","card_faces":[{"name":"Blade"},{"name":"Dagger"}]},
              {"name":"Face // Back","layout":"transform","card_faces":[{"name":"Face"},{"name":"Back","type_line":"Creature — Token"}]},
              {"name":"Goblin!","layout":"normal"},
              {"name":" / Alpha","layout":"token"},
              {"name":"Alpha","layout":"normal"},
              {"name":"Mirror!","layout":"token"},
              {"name":"Front // Mirror","layout":"transform","card_faces":[{"name":"Front"},{"name":"Mirror"}]},
              {"name":"Tokenized","layout":"normal","type_line":"Artifact — Tokenized"}
            ]
            """;
        using var bulk = new MemoryStream(Encoding.UTF8.GetBytes(json));

        var lists = await NonDeckCardListGenerator.GenerateAsync(bulk);

        Assert.Equal(
            new[] { " / Alpha", "Art", "Back", "Emblem", "Face", "Face // Back", "Goblin", "Mirror!", "Role", "Spirit", "Spirit // Zombie", "Treasure", "Zombie" },
            lists.Names);
        Assert.Equal(new[] { "Alpha", "Goblin!", "Mirror" }, lists.RealCollisions);
    }

    [Fact]
    public void Load_HashesExactBytesAndMatchesRawNamesCaseInsensitively()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            File.WriteAllBytes(Path.Combine(directory.FullName, NonDeckCardLists.NamesFileName), Encoding.UTF8.GetBytes("Goblin\r\n / Alpha\n"));
            File.WriteAllBytes(Path.Combine(directory.FullName, NonDeckCardLists.RealCollisionsFileName), Encoding.UTF8.GetBytes("Spirit!\r\nÆther"));

            var lists = NonDeckCardLists.Load(directory.FullName);

            Assert.True(lists.Names.Contains("goblin"));
            Assert.True(lists.Names.Contains(" / alpha"));
            Assert.False(lists.Names.Contains("Goblin!"));
            Assert.False(lists.Names.Contains("/ Alpha"));
            Assert.Equal(new[] { "Spirit!", "Æther" }, lists.RealCollisions);
            Assert.Equal("faee986e5b5cbbff19ce0ee7307f009c0be41a1e742fdf081478ba8806103974", lists.NamesSha256);
            Assert.Equal("447926e1168a2cf2f03d4136cf49c64d1734922874cd7f71fba471f36ebf8502", lists.RealCollisionsSha256);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void Load_ResolvesBothShippedFilesFromTheApplicationDirectory()
    {
        var lists = NonDeckCardLists.Load();

        Assert.Equal(64, lists.NamesSha256.Length);
        Assert.Equal(64, lists.RealCollisionsSha256.Length);
    }

    [Fact]
    public async Task Command_WritesBothListsInOrdinalOrderWithUtf8AndLf()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var bulk = Path.Combine(directory.FullName, "oracle-cards.json");
            var output = Path.Combine(directory.FullName, "lists");
            await File.WriteAllTextAsync(bulk, """
                [
                  {"name":"Æther!","layout":"token"},
                  {"name":"beta!","layout":"token"},
                  {"name":"Zebra!","layout":"token"},
                  {"name":"Æther","layout":"normal"},
                  {"name":"beta","layout":"normal"},
                  {"name":"Zebra","layout":"normal"},
                  {"name":"Zebra!","layout":"token"}
                ]
                """);
            var root = new RootCommand();
            root.AddCommand(NonDeckCardListsCommand.Create());

            var exitCode = await AgentToolCommandLine.InvokeAsync(root,
                ["generate-non-deck-card-lists", "--scryfall-bulk", bulk, "--out-dir", output]);

            Assert.Equal(0, exitCode);
            Assert.Equal(Encoding.UTF8.GetBytes("Zebra!\nbeta!\nÆther!\n"),
                await File.ReadAllBytesAsync(Path.Combine(output, NonDeckCardLists.NamesFileName)));
            Assert.Equal(Encoding.UTF8.GetBytes("Zebra\nbeta\nÆther\n"),
                await File.ReadAllBytesAsync(Path.Combine(output, NonDeckCardLists.RealCollisionsFileName)));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
