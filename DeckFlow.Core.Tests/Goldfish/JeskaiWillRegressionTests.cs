using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishStationTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class JeskaiWillRegressionTests
{
    /// <summary>The pilot exchanges a small hand for five cards and keeps a hand of five.</summary>
    [Theory]
    [InlineData(2, true)]
    [InlineData(5, false)]
    public void Cast_WillOfTheJeskai_ExchangesOnlySmallHands(int otherCards, bool exchange)
    {
        var player = OpenWithWill(Blank);
        player.Draw(otherCards - 2);
        int[] originalHand = player.Hand.Where(id => id != 1).ToArray();
        int librarySize = player.Library.Length;
        Assert.Contains(1, player.Hand);
        Assert.Equal(otherCards, originalHand.Length);
        Assert.True(librarySize >= 10);
        Assert.Empty(player.Graveyard);
        Assert.True(player.Mana.Pay(player.CostToPay(1, out int tax), tax));

        Assert.True(player.Cast(1));

        Assert.Equal(librarySize - (exchange ? 5 : 0), player.Library.Length);
        Assert.Equal(5, player.Hand.Count);
        foreach (int id in originalHand)
        {
            Assert.Equal(exchange, player.Graveyard.Contains(id));
            Assert.Equal(!exchange, player.Hand.Contains(id));
        }
    }

    /// <summary>Leftovers spend mana on a vanilla spell while holding Will when its exchange is unavailable.</summary>
    [Theory]
    [InlineData(5, 5)]
    [InlineData(2, 4)]
    public void Leftovers_KeepWillWhenItsExchangeIsUnavailable(int otherCards, int librarySize)
    {
        const int willId = 1;
        const int vanillaId = 6;
        var player = OpenWithWill(Spell("Vanilla", 1));
        player.Draw(otherCards - 2);
        player.MillFromTop(player.Library.Length - librarySize);
        Assert.Equal(otherCards + 1, player.Hand.Count);
        Assert.Equal(librarySize, player.Library.Length);
        Assert.Equal(0, player.Policy.Score(willId, player.Card(willId)));
        Assert.Equal(0, player.Policy.Score(vanillaId, player.Card(vanillaId)));
        Assert.True(player.Mana.Pay(player.CostToPay(willId, out int tax), tax, spend: false));

        GoldfishLeftovers.Play(player);

        Assert.Contains(willId, player.Hand);
        Assert.DoesNotContain(vanillaId, player.Hand);
    }

    /// <summary>A short library prevents the pilot from casting Will and its forced cast preserves both zones.</summary>
    [Fact]
    public void WillOfTheJeskai_WithFourLibraryCards_DoesNotExchangeHand()
    {
        const int willId = 1;
        var player = OpenWithWill(Blank);
        player.MillFromTop(player.Library.Length - 4);
        int[] originalHand = player.Hand.ToArray();
        int[] library = player.Library.ToArray();
        Assert.Equal(3, originalHand.Length);
        Assert.Contains(willId, originalHand);
        Assert.Equal(4, library.Length);

        Assert.Equal(GoldfishCastResult.None, player.Policy.CastNext());
        Assert.Equal(originalHand, player.Hand.ToArray());
        Assert.True(player.Mana.Pay(player.CostToPay(willId, out int tax), tax));
        Assert.True(player.Cast(willId));

        Assert.Equal(originalHand.Where(id => id != willId).ToArray(), player.Hand.ToArray());
        Assert.Equal(library, player.Library.ToArray());
    }

    /// <summary>Opens with Will, two other cards, and enough untapped lands to cast Will.</summary>
    private static GoldfishPlayer OpenWithWill(GoldfishCard otherCard)
    {
        var will = Profile(Card("Will of the Jeskai", "Sorcery",
            "Choose one. If you control a commander as you cast this spell, you may choose both instead.\n"
            + "• Each player may discard their hand and draw five cards.\n"
            + "• Each instant and sorcery card in your graveyard gains flashback until end of turn. "
            + "The flashback cost is equal to its mana cost.", "{3}{R}", 4))
            .Library.Single(card => card.Name == "Will of the Jeskai");
        var mountain = Profile(Card("Mountain", "Basic Land — Mountain", "({T}: Add {R}.)") with
        {
            ProducedMana = ["R"],
        })
            .Library.Single(card => card.Name == "Mountain");
        var player = Player(will, mountain, Land, Land, Land, otherCard);
        player.Open();
        for (int id = 2; id <= 5; id++)
        {
            Assert.True(player.Hand.Remove(id));
            player.EnterLand(id);
        }

        return player;
    }
}
