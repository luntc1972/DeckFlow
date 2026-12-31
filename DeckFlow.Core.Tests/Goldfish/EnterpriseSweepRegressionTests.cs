using DeckFlow.Core.Manabase;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishStationTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class EnterpriseSweepRegressionTests
{
    /// <summary>A sweep counts only its own removals and leaves one reborn Enterprise in either board order.</summary>
    [Theory]
    [InlineData(true, 4)]
    [InlineData(false, 1)]
    public void SweepCreatures_RebornEnterpriseDestroysTappedCrew_ReturnsOneShip(bool shipFirst, int expectedDestroyed)
    {
        const string shipName = "U.S.S. Enterprise-E, Sovereign";
        const string rebirthName = "Malakir Rebirth // Malakir Mire";
        var profiles = Profile(
            Card(shipName, "Legendary Artifact — Spacecraft",
                "When U.S.S. Enterprise-E enters, destroy all tapped creatures.\n"
                + "Station (Tap another creature you control: Put charge counters equal to its power on this Spacecraft. "
                + "Station only as a sorcery. It's an artifact creature at 8+.)\n"
                + "8+ | Flying, vigilance", "{3}{W}{W}", 5) with
            {
                Power = "7",
                Toughness = "7",
                Keywords = ["Station"],
            },
            new ScryfallCardData
            {
                Name = rebirthName,
                TypeLine = "Instant // Land",
                Cmc = 1,
                Layout = "modal_dfc",
                ProducedMana = ["B"],
                CardFaces =
                [
                    new ScryfallFaceData
                    {
                        Name = "Malakir Rebirth",
                        ManaCost = "{B}",
                        TypeLine = "Instant",
                        OracleText = "Choose target creature. You lose 2 life. Until end of turn, that creature gains "
                            + "\"When this creature dies, return it to the battlefield tapped under its owner's control.\"",
                    },
                    new ScryfallFaceData
                    {
                        Name = "Malakir Mire",
                        ManaCost = "",
                        TypeLine = "Land",
                        OracleText = "This land enters tapped.\n{T}: Add {B}.",
                    },
                ],
            });
        var ship = profiles.Library.Single(card => card.Name == shipName);
        var rebirth = profiles.Library.Single(card => card.Name == rebirthName);
        var crewCard = Creature("Crew", 3);
        var player = Player(crewCard, crewCard, crewCard, ship, rebirth);
        player.Open();
        Assert.False(player.BatchDeaths);

        for (int id = 1; id <= 3; id++)
        {
            Assert.True(player.Hand.Remove(id));
            player.Resolve(id);
        }

        var crew = player.Board.ToArray();
        Assert.True(player.Cast(4, free: true));
        var originalShip = Assert.Single(player.Board, permanent => permanent.Card == ship);
        player.AddCharge(originalShip, 8);
        foreach (var member in crew)
        {
            player.Tap(member);
        }

        double startingLife = player.Driver.Life;
        Assert.True(player.Cast(5, free: true));
        Assert.Equal(startingLife - 2, player.Driver.Life);
        Assert.Contains(5, player.Graveyard);
        Assert.Equal(3, crew.Length);
        Assert.All(crew, member =>
        {
            Assert.True(member.Creature);
            Assert.True(member.Tapped);
            Assert.Contains(member, player.Board);
        });
        Assert.Equal(4, player.Board.Count);
        if (shipFirst)
        {
            Assert.True(player.Board.Remove(originalShip));
            player.Board.Insert(0, originalShip);
        }
        Assert.Same(originalShip, player.Board[shipFirst ? 0 : player.Board.Count - 1]);
        Assert.True(originalShip.Creature);
        Assert.False(originalShip.Tapped);

        int destroyed = player.SweepCreatures();

        Assert.Equal(expectedDestroyed, destroyed);
        Assert.True(originalShip.Removed);
        Assert.All(crew, member => Assert.True(member.Removed));
        Assert.Equal(new[] { 1, 2, 3, 5 }, player.Graveyard.Order().ToArray());
        var returnedShip = Assert.Single(player.Board);
        Assert.Equal(originalShip.Id, returnedShip.Id);
        Assert.NotSame(originalShip, returnedShip);
        Assert.True(returnedShip.Tapped);
    }
}
