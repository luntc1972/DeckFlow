using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Verifies that ordinary permanent entries trigger Altar of the Brood milling.</summary>
public sealed class TableAltarTests
{
    private static readonly GoldfishCard Altar = Read("Altar of the Brood", "Artifact",
        "Whenever another permanent you control enters, each opponent mills a card.", "{1}", 1);
    private static readonly GoldfishCard Academy = Read("Academy Manufactor", "Artifact Creature",
        "If you would create a Clue, Food, or Treasure token, instead create one of each.", "{3}", 3);
    private static readonly GoldfishCard OtherArtifact = Read("Other Artifact", "Artifact", "", "{1}", 1);
    private static readonly GoldfishCard Ulamog = Spell("Ulamog, the Infinite Gyre", 11) with
    {
        OracleText = "When Ulamog is put into a graveyard from anywhere, its owner shuffles their graveyard into their library.",
    };

    /// <summary>Altar ignores itself and counts each subsequent land, noncreature, creature and physical token entry.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Run_AltarMillsForOtherPermanents_StopsAtUnresolvedReshuffle(bool reshuffler)
    {
        GoldfishDeck[] decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [Altar, Land, OtherArtifact, Academy]);
        if (reshuffler)
        {
            decks[1] = Deck([Blank], Enumerable.Repeat(Ulamog, 20).ToArray());
        }

        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        game.Run(default, active =>
        {
            if (active != game.Seats[0] || active.OwnTurns != 1)
            {
                return;
            }

            GoldfishPlayer player = active.Player;
            int[] before = game.Seats.Select(seat => seat.Player.Library.Length).ToArray();
            player.Resolve(Find(player, Altar.Name));
            Assert.Equal(before, game.Seats.Select(seat => seat.Player.Library.Length));

            player.EnterLand(Find(player, Land.Name));
            player.Resolve(Find(player, OtherArtifact.Name));
            player.Resolve(Find(player, Academy.Name));
            player.MakeTokens(GoldfishTokenType.Clue, 2);
            GoldfishEffects.CreateToken(player, 1);

            Assert.Equal(2, player.ResourceTokenCount(GoldfishTokenType.Treasure));
            using (player.ReplayAltarMill(mill: true))
            {
                player.MakeTokens(GoldfishTokenType.Food, 1);
            }

            Assert.Equal(before[0], player.Library.Length);
            foreach (TableGame.Seat opponent in game.Seats.Skip(1))
            {
                bool blocked = reshuffler && opponent.Position == 1;
                Assert.Equal(before[opponent.Position] - (blocked ? 0 : 10), opponent.Player.Library.Length);
                Assert.Null(opponent.Loss);
            }

            player.MakeTokens(GoldfishTokenType.Food, 1);
            int after = before[2] - 13;
            Assert.Equal(after, game.Seats[2].Player.Library.Length);
        });
    }

    /// <summary>Finds the card's actual hand ID so the fixture can resolve it from the deck.</summary>
    private static int Find(GoldfishPlayer player, string name) => Assert.Single(player.Hand, id => player.Card(id).Name == name);

    /// <summary>Builds a card profile from the exact printed text used in the Altar fixture.</summary>
    private static GoldfishCard Read(string name, string type, string oracle, string cost, double manaValue) =>
        Assert.Single(GoldfishCardProfilerTests.Profile(GoldfishCardProfilerTests.Card(name, type, oracle, cost, manaValue)
            with
        {
            Power = "1",
            Toughness = "3",
        }).Library, card => card.Name == name);
}
