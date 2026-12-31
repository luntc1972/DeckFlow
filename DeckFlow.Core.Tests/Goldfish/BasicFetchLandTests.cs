using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishStationTests;
using Xunit;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Checks basic fetch land entry and search behavior.</summary>
public sealed class BasicFetchLandTests
{
    private const string BasicFetch = "{T}, Sacrifice this land: Search your library for a basic land card, put it onto the battlefield tapped, then shuffle.";

    /// <summary>Checks that the fetched basic enters tapped regardless of the land count.</summary>
    [Theory]
    [InlineData("Evolving Wilds", 0)]
    [InlineData("Evolving Wilds", 3)]
    [InlineData("Terramorphic Expanse", 0)]
    [InlineData("Terramorphic Expanse", 3)]
    public void EnterLand_WithBasicAvailable_SacrificesFetchAndPutsBasicInTapped(string name, int otherLands)
    {
        GoldfishPlayer player = OpenFetch(name, BasicFetch, otherLands, Land);

        player.EnterLand(1);

        Assert.Contains(1, player.Graveyard);
        Assert.DoesNotContain(player.Board, permanent => permanent.Id == 1);
        Assert.True(Assert.Single(player.Board, permanent => permanent.Id == 8).Tapped);
        Assert.Equal(otherLands + 1, player.Board.Count);
    }

    /// <summary>Checks that neither fetch is sacrificed when only nonbasic lands are available.</summary>
    [Theory]
    [InlineData("Evolving Wilds")]
    [InlineData("Terramorphic Expanse")]
    public void EnterLand_WithoutBasicAvailable_KeepsFetch(string name)
    {
        GoldfishPlayer player = OpenFetch(name, BasicFetch, 0, Land with { IsBasicLand = false });
        int librarySize = player.Library.Length;

        player.EnterLand(1);

        var fetch = Assert.Single(player.Board);
        Assert.Equal(1, fetch.Id);
        Assert.False(fetch.Tapped);
        Assert.DoesNotContain(1, player.Graveyard);
        Assert.Equal(librarySize, player.Library.Length);
    }

    /// <summary>Checks that an opposing Archivist receives one reward for the fetch.</summary>
    [Theory]
    [InlineData("Evolving Wilds")]
    [InlineData("Terramorphic Expanse")]
    public void EnterLand_WithOpposingArchivist_TriggersOneSearch(string name)
    {
        var archivist = Profile(Card("Archivist of Oghma", "Creature — Halfling Cleric",
            "Flash\nWhenever an opponent searches their library, you gain 1 life and draw a card.", "{1}{W}", 2)).Library[0];
        TableGame table = new([Deck([Blank], [archivist]),
            Deck([Blank], [Fetch(name, BasicFetch), .. Enumerable.Repeat(Blank, 6), Land]),
            Deck([Blank], []), Deck([Blank], [])], 7, 0,
            script: new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true });
        var observer = table.Seats[0];
        observer.Player.Open();
        Assert.True(observer.Player.Hand.Remove(1));
        observer.Player.Resolve(1);
        GoldfishPlayer player = table.Seats[1].Player;
        player.Open();
        player.Hand.Remove(1);
        var before = (observer.Life, Hand: observer.Player.Hand.Count);

        player.EnterLand(1);

        Assert.Equal((before.Life + 1, before.Hand + 1), (observer.Life, observer.Player.Hand.Count));
    }

    /// <summary>Guards Fabled Passage's distinct four-land threshold.</summary>
    [Theory]
    [InlineData(2, true)]
    [InlineData(3, false)]
    public void EnterLand_FabledPassage_UsesFourLandThreshold(int otherLands, bool tapped)
    {
        GoldfishPlayer player = OpenFetch("Fabled Passage",
            BasicFetch + " Then if you control four or more lands, untap that land.", otherLands, Land);

        player.EnterLand(1);

        Assert.Contains(1, player.Graveyard);
        Assert.Equal(tapped, Assert.Single(player.Board, permanent => permanent.Id == 8).Tapped);
    }

    /// <summary>Opens with the fetch, with the search target below the opening hand.</summary>
    private static GoldfishPlayer OpenFetch(string name, string oracle, int otherLands, GoldfishCard target)
    {
        GoldfishPlayer player = Player([Fetch(name, oracle), .. Enumerable.Repeat(Land, otherLands),
            .. Enumerable.Repeat(Blank, 6 - otherLands), target]);
        player.Open();
        player.Hand.Remove(1);
        for (int id = 2; id < 2 + otherLands; id++)
        {
            player.Hand.Remove(id);
            player.EnterLand(id);
        }

        return player;
    }

    /// <summary>Profiles the printed fetch land.</summary>
    private static GoldfishCard Fetch(string name, string oracle) => Profile(Card(name, "Land", oracle)).Library[0];
}
