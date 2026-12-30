using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Cyberdrive Awakener resolves temporary artifact animation and grants static flying.</summary>
public sealed class CyberdriveAwakenerTests
{
    /// <summary>Verifies that the pilot models the artifact animation and flying abilities.</summary>
    [Fact]
    public void Profile_CyberdriveAwakener_ReadsBothAbilities()
    {
        Assert.Equal(GoldfishCardStatus.Full, Awakener().ReadingStatus);
    }

    /// <summary>Verifies that eligible controlled artifacts become creatures until the turn ends.</summary>
    [Fact]
    public void Resolve_AnimatesControlledArtifactLandAndRockUntilEndOfTurn()
    {
        TableGame game = Setup();
        GoldfishPlayer player = game.Seats[0].Player;
        Permanent land = AddArtifact(player, land: true);
        Permanent rock = AddArtifact(player);
        Permanent opponentRock = AddArtifact(game.Seats[1].Player);
        Permanent existingCreature = AddCreature(game.Seats[0], Creature("Artifact creature", 7) with
        {
            Types = CardType.Artifact | CardType.Creature,
            Toughness = 6,
        });
        game.Run(default, seat =>
        {
            if (game.Turn == 1)
            {
                Permanent newlyPlayed = AddArtifact(player, turn: 1);
                player.Resolve(1);
                Permanent futureArtifact = AddArtifact(player, turn: 1);

                Assert.All(new[] { land, rock, newlyPlayed }, artifact =>
                {
                    Assert.True(artifact.Creature);
                    Assert.Equal(4, GoldfishEffects.Power(player, artifact));
                    Assert.Equal(4, GoldfishEffects.Toughness(player, artifact));
                });
                Assert.True(land.Land);
                Assert.True(player.Ready(rock));
                Assert.False(player.Ready(newlyPlayed));
                Assert.False(opponentRock.Creature);
                Assert.False(futureArtifact.Creature);
                Assert.Equal(7, GoldfishEffects.Power(player, existingCreature));
                Assert.Equal(6, GoldfishEffects.Toughness(player, existingCreature));
                Assert.True(GoldfishEffects.HasFlying(player, existingCreature));

                Permanent awaken = player.Board.Single(permanent => permanent.Card.Name == "Cyberdrive Awakener");
                player.Remove(awaken);

                Assert.True(rock.Creature);
                Assert.False(GoldfishEffects.HasFlying(player, rock));
            }
            else if (game.Turn == 2)
            {
                Assert.False(rock.Creature);
                Assert.False(land.Creature);
                Assert.True(existingCreature.Creature);
            }
        });
    }

    /// <summary>Verifies that a Treasure used in combat cannot be spent once combat has removed it.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Attack_AnimatedTreasure_UsesRealCombatAndCannotBeSpentAfterward(bool reach)
    {
        TableGame game = Setup();
        GoldfishPlayer player = game.Seats[0].Player;
        player.MakeTokens(GoldfishTokenType.Treasure, 1);
        game.Seats[1].Life = 4;
        Permanent blocker = AddCreature(game.Seats[1], Creature("Guard", 4) with { Toughness = 4, HasReach = reach });
        game.Run(default, seat =>
        {
            if (game.Turn == 1)
            {
                player.MakeTokens(GoldfishTokenType.Treasure, 1);
                player.Resolve(1);

                Assert.Equal(1, player.Mana.Treasure);
                GoldfishCombat.Attack(player);

                Assert.Equal(reach ? 4d : 0d, game.Seats[1].Life);
                Assert.Equal(reach, blocker.Removed);
                Assert.Equal(0, player.Mana.Treasure);
            }
            else if (game.Turn == 2)
            {
                // The new Treasure becomes usable after the animation ends. The attacker is still tapped or died.
                Assert.Equal(1, player.Mana.Treasure);
                Assert.DoesNotContain(player.Board, permanent => permanent.Id < 0 && permanent.Creature);
            }
        });
    }

    /// <summary>Creates the table fixture for Cyberdrive's timed animation.</summary>
    private static TableGame Setup()
    {
        GoldfishDeck[] decks = Create();
        GoldfishDeck seat = decks[0];
        decks[0] = new GoldfishDeck(seat.Commanders, [Awakener(), .. seat.Library.Skip(1)], []);
        return new TableGame(decks, 7, 0, [0, 1, 2, 3], new GoldfishScript { KeepOpeningHand = true });
    }

    /// <summary>Builds Cyberdrive Awakener with its printed combat and entry abilities.</summary>
    private static GoldfishCard Awakener()
    {
        var data = GoldfishCardProfilerTests.Card("Cyberdrive Awakener", "Artifact Creature — Construct",
            "Flying\nOther artifact creatures you control have flying.\nWhen this creature enters, each noncreature artifact you control becomes a 4/4 artifact creature until end of turn.",
            "{5}{U}", 6) with
        {
            Power = "4",
            Toughness = "4",
        };
        return GoldfishCardProfilerTests.Profile(data).Library.Single(card => card.Name == "Cyberdrive Awakener");
    }

    /// <summary>Places a controlled artifact with the requested battlefield state.</summary>
    private static Permanent AddArtifact(GoldfishPlayer player, bool land = false, int turn = 0)
    {
        var card = new GoldfishCard { Name = "Artifact", Types = land ? CardType.Artifact | CardType.Land : CardType.Artifact };
        var permanent = new Permanent(card, -1, turn, land, false, 0);
        player.Board.Add(permanent);
        return permanent;
    }
}
