using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Exercises Extruder's native Echo upkeep cost.</summary>
public sealed class GoldfishExtruderTests
{
    private static readonly GoldfishCard Extruder = Assert.Single(GoldfishCardProfilerTests.Profile(
        GoldfishCardProfilerTests.Card("Extruder", "Artifact Creature — Juggernaut",
            "Echo {4} (At the beginning of your upkeep, if this came under your control since the beginning of your last upkeep, sacrifice it unless you pay its echo cost.)"
            + "\nSacrifice an artifact: Put a +1/+1 counter on target creature.", "{4}", 4)
        with
        {
            Power = "4",
            Toughness = "3",
        }).Library, card => card.Name == "Extruder");

    /// <summary>Extruder requires the real payment at its first upkeep and does not bill the following upkeep.</summary>
    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public void StartOwnTurn_ExtruderEcho_PaysOrSacrificesOnce(int lands)
    {
        TableGame game = CreateGame();
        GoldfishPlayer.Permanent? extruder = null;
        game.Run(default, seat =>
        {
            if (seat != game.Seats[0])
            {
                return;
            }

            GoldfishPlayer player = seat.Player;
            if (seat.OwnTurns == 1)
            {
                extruder = Add(player, Extruder, -10);
                for (int i = 0; i < lands; i++)
                {
                    player.Board.Add(new GoldfishPlayer.Permanent(Land, -20 - i, game.Turn, true, false, 0, seat.OwnTurns));
                }

                Assert.False(extruder.Removed);
            }
            else if (seat.OwnTurns == 2)
            {
                Assert.NotNull(extruder);
                Assert.Equal(lands == 4, player.Board.Contains(extruder));
                Assert.Equal(lands == 4, extruder.EchoPaid);
                Assert.Equal(lands == 4 ? 4 : 0, player.Board.Count(piece => piece.Land && piece.Tapped));
            }
            else if (seat.OwnTurns == 3)
            {
                Assert.Equal(lands == 4, player.Board.Contains(extruder!));
                Assert.DoesNotContain(player.Board, piece => piece.Land && piece.Tapped);
            }
        });
    }

    /// <summary>The ordinary activation needs a real artifact and gives its counter to a legal creature.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Activate_ExtruderSpendsArtifactAndTargetsCreature(bool clue, bool permanent)
    {
        TableGame game = CreateGame();
        game.Run(default, seat =>
        {
            if (seat != game.Seats[0] || seat.OwnTurns != 1)
            {
                return;
            }

            GoldfishPlayer player = seat.Player;
            GoldfishPlayer.Permanent extruder = Add(player, Extruder, -10);
            extruder.Tapped = true;
            var creature = Spell("Threat", 0) with
            {
                IsCreature = true,
                IsPermanent = true,
                Types = CardType.Creature,
                Power = 5,
                Toughness = 5,
            };
            GoldfishPlayer.Permanent target = Add(player, creature, -11);
            GoldfishPlayer.Permanent protectedTarget = Add(player, creature with { Power = 9, OracleText = "Shroud" }, -12);
            GoldfishPlayer.Permanent? artifact = permanent
                ? Add(player, Blank with { Name = "Spent Bauble", IsPermanent = true, Types = CardType.Artifact }, -13)
                : null;
            if (clue)
            {
                player.MakeTokens(GoldfishTokenType.Clue, 1);
            }

            player.Policy.Activate();

            Assert.Equal(clue || permanent ? 1 : 0, target.PowerCounters);
            Assert.Equal(0, protectedTarget.PowerCounters);
            Assert.Equal(0, player.ResourceTokenCount(GoldfishTokenType.Clue));
            Assert.Equal(permanent, artifact?.Removed ?? false);
            Assert.False(extruder.Removed);
        });
    }

    /// <summary>Creates a table fixture for Extruder with the supplied cards.</summary>
    private static TableGame CreateGame()
    {
        GoldfishDeck[] decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [Extruder]);
        return new TableGame(decks, 7, 0, [0, 1, 2, 3], new GoldfishScript { KeepOpeningHand = true });
    }

    /// <summary>Places the named fixture card on the player's battlefield.</summary>
    private static GoldfishPlayer.Permanent Add(GoldfishPlayer player, GoldfishCard card, int id)
    {
        var permanent = new GoldfishPlayer.Permanent(card, id, player.Driver.Turn, false, false, card.Power, player.Driver.OwnTurns);
        player.Board.Add(permanent);
        return permanent;
    }
}
