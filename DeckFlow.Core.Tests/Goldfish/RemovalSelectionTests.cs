using DeckFlow.Core.Goldfish;
using Xunit;
using static DeckFlow.Core.Tests.Goldfish.ChainedLifeLossTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Checks that unaffordable removal does not prevent the pilot from casting other spells.</summary>
public sealed class RemovalSelectionTests
{
    /// <summary>Continues casting the hand when removal of Cutthroat would be lethal and casts it when safe.</summary>
    [Theory]
    [InlineData("Hero's Downfall", "{1}{B}{B}", 3, "Destroy target creature or planeswalker.", 1, false)]
    [InlineData("Hero's Downfall", "{1}{B}{B}", 3, "Destroy target creature or planeswalker.", 2, true)]
    [InlineData("Terminate", "{B}{R}", 2, "Destroy target creature. It can't be regenerated.", 1, false)]
    [InlineData("Beast Within", "{2}{G}", 3, "Destroy target permanent. Its controller creates a 3/3 green Beast creature token.", 1, false)]
    [InlineData("Infernal Grasp", "{1}{B}", 2, "Destroy target creature. You lose 2 life.", 3, false)]
    public void CastNext_WithRemovalAgainstCutthroat_CastsOtherSpellsRegardless(string name, string manaCost, int manaValue,
        string oracle, int life, bool castsRemoval)
    {
        var removal = Read(name, "Instant", oracle, manaCost, manaValue);
        var bears = Read("Grizzly Bears", "Creature — Bear", "", "{1}{G}", 2, 2, 2);
        var divination = Read("Divination", "Sorcery", "Draw two cards.", "{2}{U}", 3);
        var cutthroat = Read("Zulaport Cutthroat", "Creature — Human Rogue Ally",
            "Whenever this creature or another creature you control dies, each opponent loses 1 life and you gain 1 life.",
            "{1}{B}", 2, 1, 1);
        GoldfishCard[] lands = [BasicLand("Swamp", "B"), BasicLand("Mountain", "R"),
            BasicLand("Forest", "G"), BasicLand("Island", "U")];
        GoldfishDeck[] decks = Create();
        decks[2] = Deck([Blank], [removal, bears, divination, .. lands, .. lands, .. lands]);
        decks[0] = Deck([Blank], [cutthroat]);

        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        var caster = game.Seats[2];
        bool verified = false;
        game.Run(default, seat =>
        {
            if (seat != caster || game.Turn != 1 || verified)
            {
                return;
            }

            verified = true;
            var player = caster.Player;
            player.Hand.Clear();
            player.Hand.AddRange([1, 2, 3]);
            for (int id = 4; id <= 15; id++)
            {
                int index = player.Library.IndexOf(id);
                if (index >= 0)
                {
                    player.SetAside(index);
                }

                player.EnterLand(id);
            }

            var rival = game.Seats[0].Player;
            rival.Hand.Remove(1);
            rival.Resolve(1);
            caster.Life = life;
            int librarySize = player.Library.Length;
            while (player.Policy.CastNext() == GoldfishCastResult.Progress)
            {
            }

            Assert.Contains(player.Board, p => p.Id == 2);
            Assert.DoesNotContain(2, player.Hand);
            Assert.DoesNotContain(3, player.Hand);
            Assert.Equal(librarySize - 2, player.Library.Length);
            Assert.Equal(!castsRemoval, player.Hand.Contains(1));
            Assert.Equal(!castsRemoval, rival.Board.Exists(p => p.Id == 1));
            Assert.Equal(castsRemoval ? 1.0 : life, caster.Life);
            Assert.Null(caster.Loss);
        });
        Assert.True(verified);
    }
}
