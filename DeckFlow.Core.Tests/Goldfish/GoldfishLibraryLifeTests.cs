using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishLibraryLifeTests
{
    [Theory]
    [InlineData(false, 18, 16, 1)]
    [InlineData(true, 18, 16, 1)]
    [InlineData(false, 19, 9, 2)]
    [InlineData(true, 19, 9, 2)]
    [InlineData(false, 23, 9, 3)]
    [InlineData(true, 23, 9, 3)]
    public void DrawStep_RivalDrawLoss_ReservesLifeForAllCards(bool stack, int life, int expected, int retained)
    {
        var library = Profile(Card("Sylvan Library", "Enchantment",
            "At the beginning of your draw step, you may draw two additional cards. If you do, choose two cards in your hand drawn this turn. For each of those cards, pay 4 life or put the card on top of your library.",
            "{1}{G}", 2)).Library[0];
        var drain = TableTestDecks.Creature("Watcher", 2,
            new Effect(EffectKind.TargetOpponentLifeLoss, Trigger.OpponentDrawsCard, 2));
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [library]);
        decks[1] = Deck([Blank], [drain]);
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true },
            stackPilot: stack ? new GoldfishStackPilot { UseCardModels = true } : null);
        bool ran = false;
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var player = active.Player;
            active.Life = life;
            Assert.True(player.Cast(1, free: true));
            var rival = game.Seats[1].Player;
            Assert.True(rival.Hand.Remove(1));
            rival.Resolve(1);
            player.Hand.Clear();
            player.PlayOwnTurn();

            Assert.Equal(expected, active.Life);
            Assert.Equal(retained, player.Hand.Count);
            ran = true;
        });
        Assert.True(ran);
    }
}
