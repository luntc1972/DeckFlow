using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Deathtouch participates in table blocking, trample assignment, and simultaneous deaths.</summary>
public sealed class TableDeathtouchTests
{
    /// <summary>Verifies that Sheoldred's deathtouch kills a trampler except when indestructibility protects it.</summary>
    [Theory]
    [InlineData("Trample", true)]
    [InlineData("Trample, indestructible", false)]
    public void Attack_SheoldredBlock_DestroysOnlyDestroyableTrampler(string keywords, bool attackerDies)
    {
        GoldfishCard attacker = ReadCreature("Trampler", keywords, 7, 7);
        GoldfishCard sheoldred = ReadCreature("Sheoldred, the Apocalypse",
            "Deathtouch\nWhenever you draw a card, you gain 2 life.\nWhenever an opponent draws a card, they lose 2 life.", 4, 5);
        TableGame game = Setup(attacker, sheoldred);
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            Permanent attacking = Place(active, 0);
            TableGame.Seat defender = game.Seats[1];
            defender.Life = 3;
            Permanent blocking = Place(defender, 1);

            GoldfishCombat.Attack(active.Player);

            Assert.Equal(1, defender.Life);
            Assert.True(blocking.Removed);
            Assert.Equal(attackerDies, attacking.Removed);
        });
    }

    /// <summary>Checks that one deathtouch damage satisfies the blocker assignment before the remaining four trample through.</summary>
    [Theory]
    [InlineData("", true)]
    [InlineData("Indestructible", false)]
    public void Attack_TramplingDeathtouch_AssignsOneToBlockerAndFourToPlayer(string keywords, bool blockerDies)
    {
        TableGame game = Setup(ReadCreature("Trampler", "Trample, deathtouch", 5, 5),
            ReadCreature("Guard", keywords, 3, 6));
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            Place(active, 0);
            TableGame.Seat defender = game.Seats[1];
            defender.Life = 5;
            Permanent blocking = Place(defender, 1);

            GoldfishCombat.Attack(active.Player);

            Assert.Equal(1, defender.Life);
            Assert.Equal(blockerDies, blocking.Removed);
            Assert.Equal(4, defender.CommanderDamage![(active.Position, 0)]);
        });
    }

    /// <summary>Verifies that a deathtouch blocker with zero power cannot kill the attacker.</summary>
    [Fact]
    public void Attack_ZeroPowerDeathtouchBlocker_DealsNoLethalDamage()
    {
        TableGame game = Setup(ReadCreature("Attacker", "", 1, 2),
            ReadCreature("Guard", "Deathtouch", 0, 4));
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            Permanent attacking = Place(active, 0);
            TableGame.Seat defender = game.Seats[1];
            defender.Life = 1;
            Place(defender, 1);
            GoldfishCombat.Attack(active.Player);

            Assert.Equal(1, defender.Life);
            Assert.False(attacking.Removed);
        });
    }

    /// <summary>Profiles a creature with the supplied combat keywords and printed stats.</summary>
    private static GoldfishCard ReadCreature(string name, string oracle, int power, int toughness)
    {
        var card = Card(name, "Creature", oracle, "{4}", 4) with
        {
            Power = power.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Toughness = toughness.ToString(System.Globalization.CultureInfo.InvariantCulture),
        };
        return Profile(card).Library.Single(profile => profile.Name == name);
    }

    /// <summary>Creates the deterministic table used for the deathtouch combat cases.</summary>
    private static TableGame Setup(GoldfishCard attacker, GoldfishCard blocker)
    {
        GoldfishDeck[] decks = TableTestDecks.Create();
        decks[0] = Deck([attacker], []);
        decks[1] = Deck([Blank], [blocker]);
        return new TableGame(decks, 7, 0, [0, 1, 2, 3], new GoldfishScript { KeepOpeningHand = true });
    }

    /// <summary>Places a profiled combatant on the chosen battlefield.</summary>
    private static Permanent Place(TableGame.Seat seat, int id)
    {
        GoldfishCard card = seat.Player.Card(id);
        var permanent = new Permanent(card, id, 0, false, false, card.Power);
        seat.Player.Board.Add(permanent);
        return permanent;
    }
}
