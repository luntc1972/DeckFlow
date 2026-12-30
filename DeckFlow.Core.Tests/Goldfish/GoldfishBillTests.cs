using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Exercises Bristly Bill's landfall and counter-doubling interactions.</summary>
public sealed class GoldfishBillTests
{
    private static readonly GoldfishCard Bill = Assert.Single(GoldfishCardProfilerTests.Profile(
        GoldfishCardProfilerTests.Card("Bristly Bill, Spine Sower", "Legendary Creature — Plant Druid",
            "Landfall — Whenever a land you control enters, put a +1/+1 counter on target creature."
            + "\n{3}{G}{G}: Double the number of +1/+1 counters on each creature you control.", "{1}{G}", 2)
        with
        {
            Power = "2",
            Toughness = "2",
        }).Library, card => card.Name == "Bristly Bill, Spine Sower");

    /// <summary>One friendly target receives a counter on a real land entry, with shroud respected.</summary>
    [Fact]
    public void EnterLand_BristlyBill_ChoosesOneLegalCreature()
    {
        GoldfishPlayer player = CreatePlayer();
        GoldfishPlayer.Permanent bill = AddCreature(player, Bill, -10);
        GoldfishPlayer.Permanent legal = AddCreature(player, Creature("Larger", 3), -11);
        GoldfishPlayer.Permanent shroud = AddCreature(player, Creature("Hidden", 4) with { OracleText = "Shroud" }, -12);
        int land = Assert.Single(player.Hand, id => player.Card(id).IsLand);

        player.EnterLand(land);

        Assert.Equal(1, legal.PowerCounters);
        Assert.Equal(0, bill.PowerCounters);
        Assert.Equal(0, shroud.PowerCounters);
    }

    /// <summary>Bill's real colored cost doubles positive counters without tapping Bill or spending mana on nothing.</summary>
    [Theory]
    [InlineData(2, 1, true)]
    [InlineData(1, 1, false)]
    [InlineData(2, 0, false)]
    public void Activate_BristlyBill_DoublesOnlyWithManaAndCounters(int green, int seed, bool paid)
    {
        GoldfishPlayer player = CreatePlayer();
        GoldfishPlayer.Permanent bill = AddCreature(player, Bill, -10);
        bill.Tapped = true;
        GoldfishPlayer.Permanent other = AddCreature(player, Creature("Larger", 3), -11);
        GoldfishEffects.AddPowerCounters(player, other, seed);
        for (int i = 0; i < 5; i++)
        {
            GoldfishCard land = i < green ? Land with { LandMana = new Mana(ManaColor.Green, 1) } : Land;
            player.Board.Add(new GoldfishPlayer.Permanent(land, -20 - i, 0, true, false, 0));
        }

        player.Policy.Activate();

        Assert.Equal(paid ? 2 * seed : seed, other.PowerCounters);
        Assert.Equal(0, bill.PowerCounters);
        Assert.Equal(paid ? 5 : 0, player.Board.Count(piece => piece.Land && piece.Tapped));
    }

    /// <summary>Creates a creature card with the requested initial power.</summary>
    private static GoldfishCard Creature(string name, int power) => Spell(name, 0) with
    {
        IsCreature = true,
        IsPermanent = true,
        Types = CardType.Creature,
        Power = power,
    };

    /// <summary>Starts a game with the cards needed to exercise Bill's ability.</summary>
    private static GoldfishPlayer CreatePlayer()
    {
        var script = new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true };
        GoldfishPlayer player = new GoldfishGame(Deck([Bill], [Land]), null, 1, 0, new GoldfishStatistics(), script).Player!;
        player.Open();
        return player;
    }

    /// <summary>Places a creature on the battlefield for the counter test.</summary>
    private static GoldfishPlayer.Permanent AddCreature(GoldfishPlayer player, GoldfishCard card, int id)
    {
        var permanent = new GoldfishPlayer.Permanent(card, id, 0, false, false, card.Power);
        player.Board.Add(permanent);
        return permanent;
    }
}
