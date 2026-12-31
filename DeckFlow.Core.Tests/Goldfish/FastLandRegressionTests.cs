using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishStationTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class FastLandRegressionTests
{
    /// <summary>Fast lands enter untapped only when the player controls two or fewer other lands.</summary>
    [Theory]
    [InlineData("Seachrome Coast", "{W} or {U}", 0, false)]
    [InlineData("Seachrome Coast", "{W} or {U}", 1, false)]
    [InlineData("Seachrome Coast", "{W} or {U}", 2, false)]
    [InlineData("Seachrome Coast", "{W} or {U}", 3, true)]
    [InlineData("Spirebluff Canal", "{U} or {R}", 2, false)]
    [InlineData("Spirebluff Canal", "{U} or {R}", 3, true)]
    public void EnterLand_FastLand_ChecksOtherLands(string name, string mana, int otherLands, bool tapped)
    {
        var card = Profile(Card(name, "Land",
            "This land enters tapped unless you control two or fewer other lands.\n"
            + "{T}: Add " + mana + ".", "")).Library.Single(candidate => candidate.Name == name);
        var player = Player(card, Land, Land, Land);
        player.Open();

        for (int id = 2; id <= otherLands + 1; id++)
        {
            Assert.True(player.Hand.Remove(id));
            player.EnterLand(id);
        }

        Assert.Equal(otherLands, player.Board.Count(permanent => permanent.Land));
        Assert.True(player.Hand.Remove(1));
        player.EnterLand(1);

        var entered = Assert.Single(player.Board, permanent => permanent.Card.Name == name);
        Assert.Equal(tapped, entered.Tapped);
    }
}
