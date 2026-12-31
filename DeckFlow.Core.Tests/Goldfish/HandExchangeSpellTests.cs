using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishStationTests;
using Xunit;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Checks casting decisions and resolution for optional hand exchanges.</summary>
public sealed class HandExchangeSpellTests
{
    private const string Snort = "Snort";
    private const string Technique = "Raphael's Technique";
    private const string Will = "Will of the Jeskai";

    /// <summary>Checks that casting replaces every other hand card with the specified draw.</summary>
    [Theory]
    [InlineData(Snort, 5)]
    [InlineData(Technique, 7)]
    [InlineData(Will, 5)]
    public void CastNext_WithSmallHand_DiscardsRestAndDrawsReplacement(string name, int draw)
    {
        GoldfishPlayer player = OpenExchange(name, draw - 1, draw);
        int[] discarded = player.Hand.Where(id => id != 1).ToArray();
        int[] drawn = player.Library.ToArray();

        Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());

        Assert.Equal(drawn.Order(), player.Hand.Order());
        Assert.Contains(1, player.Graveyard);
        Assert.All(discarded, id => Assert.Contains(id, player.Graveyard));
    }

    /// <summary>Checks that a full hand or a short library makes the exchange undesirable.</summary>
    [Theory]
    [InlineData(Snort, 5, 5)]
    [InlineData(Snort, 4, 4)]
    [InlineData(Technique, 7, 7)]
    [InlineData(Technique, 6, 6)]
    [InlineData(Will, 5, 5)]
    [InlineData(Will, 4, 4)]
    public void CastNext_WhenExchangeWouldNotHelp_KeepsHand(string name, int otherCards, int librarySize)
    {
        GoldfishPlayer player = OpenExchange(name, otherCards, librarySize);
        int[] hand = player.Hand.ToArray();

        Assert.Equal(GoldfishCastResult.None, player.Policy.CastNext());

        Assert.Equal(hand, player.Hand.ToArray());
        Assert.Equal(librarySize, player.Library.Length);
    }

    /// <summary>Checks that Snort pays its flashback cost, exchanges the hand and cannot be cast again.</summary>
    [Fact]
    public void CastNext_WithSnortInGraveyard_PaysFlashbackCostAndExilesAfterExchange()
    {
        GoldfishPlayer player = OpenExchange(Snort, 2, 10);
        Assert.True(player.Hand.Remove(1));
        player.RecordGraveyardCard(1);
        int[] discarded = player.Hand.ToArray();
        int[] drawn = player.Library[^5..].ToArray();

        Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());

        Assert.All(player.Board, permanent => Assert.True(permanent.Tapped));
        Assert.Equal(drawn.Order(), player.Hand.Order());
        Assert.All(discarded, id => Assert.Contains(id, player.Graveyard));
        Assert.DoesNotContain(1, player.Hand);
        Assert.DoesNotContain(1, player.Library.ToArray());
        Assert.DoesNotContain(1, player.Graveyard);

        player.DiscardCards(player.Hand.Count);
        player.StartOwnTurn();

        Assert.Equal(GoldfishCastResult.None, player.Policy.CastNext());
        Assert.Empty(player.Hand);
        Assert.Equal(5, player.Library.Length);
    }

    /// <summary>Supplies red mana and sets the exact hand and library sizes independently.</summary>
    private static GoldfishPlayer OpenExchange(string name, int otherCards, int librarySize)
    {
        GoldfishCard spell = name switch
        {
            Snort => Profile(Card(Snort, "Sorcery",
                "Each player may discard their hand and draw five cards. Then Snort deals 5 damage to each opponent who discarded their hand this way.\n"
                + "Flashback {5}{R} (You may cast this card from your graveyard for its flashback cost. Then exile it.)",
                "{3}{R}", 4)).Library[0],
            Technique => Profile(Card(Technique, "Instant",
                "Sneak {2}{R} (You may cast this spell for {2}{R} if you also return an unblocked attacker you control to hand during the declare blockers step.)\n"
                + "Each player may discard their hand and draw seven cards.", "{4}{R}{R}", 6)).Library[0],
            _ => Profile(Card(Will, "Sorcery",
                "Choose one. If you control a commander as you cast this spell, you may choose both instead.\n"
                + "• Each player may discard their hand and draw five cards.\n"
                + "• Each instant and sorcery card in your graveyard gains flashback until end of turn. "
                + "The flashback cost is equal to its mana cost.", "{3}{R}", 4)).Library[0],
        };
        GoldfishCard mountain = Land with { LandMana = new Mana(ManaColor.Red, 1) };
        GoldfishPlayer player = Player([spell, .. Enumerable.Repeat(mountain, 6)]);
        player.Open();
        for (int id = 2; id <= 7; id++)
        {
            player.Hand.Remove(id);
            player.EnterLand(id);
        }

        player.Draw(player.Library.Length - librarySize);
        int[] keep = player.Hand.Where(id => id != 1).Take(otherCards).ToArray();
        player.Hand.RemoveAll(id => id != 1 && !keep.Contains(id));
        return player;
    }
}
