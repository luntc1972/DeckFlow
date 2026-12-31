using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishStationTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class JeskaiWillPolicyTests
{
    /// <summary>Will comes before an affordable creature with a small hand and is skipped with a full hand.</summary>
    [Theory]
    [InlineData(3, true)]
    [InlineData(5, false)]
    public void CastNext_ChoosesWillOfTheJeskaiOnlyForSmallHands(int otherCards, bool castsWill)
    {
        var will = Profile(Card("Will of the Jeskai", "Sorcery",
            "Choose one. If you control a commander as you cast this spell, you may choose both instead.\n"
            + "• Each player may discard their hand and draw five cards.\n"
            + "• Each instant and sorcery card in your graveyard gains flashback until end of turn. "
            + "The flashback cost is equal to its mana cost.", "{3}{R}", 4)).Library.Single(card => card.Name == "Will of the Jeskai");
        var mountain = Profile(Card("Mountain", "Basic Land — Mountain", "({T}: Add {R}.)") with
        {
            ProducedMana = ["R"],
        }).Library.Single(card => card.Name == "Mountain");
        var creature = Spell("Vanilla Creature", 4) with
        {
            Types = CardType.Creature,
            IsCreature = true,
            IsPermanent = true,
            Power = 2,
            Toughness = 2,
        };

        const int willId = 1;
        const int creatureId = 6;
        var player = Player(will, mountain, Land, Land, Land, castsWill ? creature : Blank);
        player.Open();
        for (int id = 2; id <= 5; id++)
        {
            Assert.True(player.Hand.Remove(id));
            player.EnterLand(id);
        }

        player.Draw(otherCards - 2);
        Assert.Equal(otherCards + 1, player.Hand.Count);
        Assert.Contains(willId, player.Hand);
        Assert.Contains(creatureId, player.Hand);

        Assert.Equal(castsWill ? GoldfishCastResult.Progress : GoldfishCastResult.None, player.Policy.CastNext());

        Assert.Equal(castsWill, player.Graveyard.Contains(willId));
        Assert.Equal(!castsWill, player.Hand.Contains(willId));
        Assert.DoesNotContain(player.Board, permanent => permanent.Id == creatureId);
    }
}
