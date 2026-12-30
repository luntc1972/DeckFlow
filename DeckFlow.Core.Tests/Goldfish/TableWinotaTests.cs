using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Verifies Winota's declared attack triggers, library placement, and temporary combat protection.</summary>
public sealed class TableWinotaTests
{
    private static readonly GoldfishCard Winota = Assert.Single(GoldfishCardProfilerTests.Profile(
        GoldfishCardProfilerTests.Card("Winota, Joiner of Forces", "Legendary Creature — Human Warrior",
            "Whenever a non-Human creature you control attacks, look at the top six cards of your library. "
            + "You may put a Human creature card from among them onto the battlefield tapped and attacking. "
            + "It gains indestructible until end of turn. Put the rest of the cards on the bottom of your library in a random order.",
            "{2}{R}{W}", 4)).Library, card => card.Name == "Winota, Joiner of Forces");

    /// <summary>Each real declaration gets its own top six, while the found Humans attack without a cast or declaration.</summary>
    [Fact]
    public void Attack_WinotaUsesOneLibraryLookPerNonHumanAttacker()
    {
        GoldfishCard first = Human("First Human");
        GoldfishCard second = Human("Second Human");
        GoldfishCard third = Human("Third Human");
        TableGame game = Setup([first, Blank, Blank, Blank, Blank, Blank, second, Blank, Blank, Blank, Blank, Blank, third]);
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            GoldfishPlayer player = active.Player;
            player.Resolve(0, entersTapped: true);
            AddReady(player, Body("Bird One", 1, 1), -10);
            AddReady(player, Body("Bird Two", 1, 1), -11);
            AddReady(player, Body("Original Human", 1, 1) with { CreatureSubtypes = ["Human"] }, -12);
            AddReady(player, Body("Original Changeling", 1, 1) with { OracleText = "Changeling" }, -13);
            int hand = player.Hand.Count;
            int library = player.Library.Length;
            int casts = player.CardsTakenFromOrigin;
            double[] priorLife = game.Seats.Skip(1).Select(seat => seat.Life).ToArray();

            GoldfishCombat.Attack(player);

            Assert.Equal(hand, player.Hand.Count);
            Assert.Equal(casts, player.CardsTakenFromOrigin);
            Assert.Equal(library - 2, player.Library.Length);
            Assert.Equal(third.Name, player.Card(player.TopCard).Name);
            TableGame.Seat defender = Assert.Single(game.Seats.Skip(1), seat => seat.Life != priorLife[seat.Position - 1]);
            Assert.Equal(priorLife[defender.Position - 1] - 10, defender.Life);
            Assert.True(Assert.Single(player.Board, permanent => permanent.Card == first).Tapped);
            Assert.True(Assert.Single(player.Board, permanent => permanent.Card == second).Tapped);
            Assert.Single(player.Board, permanent => permanent.Id == 0);
        });
    }

    /// <summary>The entered Human can be blocked immediately, survives lethal damage, then loses protection at turn end.</summary>
    [Fact]
    public void Attack_WinotaHumanJoinsBlockFormationAndSurvivesOnlyThisTurn()
    {
        GoldfishCard human = Human("Blocking Test Human");
        TableGame game = Setup([human]);
        game.Run(default, active =>
        {
            GoldfishPlayer player = game.Seats[0].Player;
            if (game.Turn == 1)
            {
                player.Resolve(0, entersTapped: true);
                AddReady(player, Body("Flying Bird", 1, 1) with { HasFlying = true }, -10);
                AddReady(game.Seats[1].Player, Body("Ground Blocker", 4, 4), -20);
                double priorLife = game.Seats[1].Life;

                GoldfishCombat.Attack(player);

                Assert.Equal(priorLife - 1, game.Seats[1].Life);
                GoldfishPlayer.Permanent entered = Assert.Single(player.Board, permanent => permanent.Card == human);
                Assert.True(entered.Tapped);
                Assert.False(entered.Removed);
                Assert.False(TableProtection.IsActive(player, entered));
                var exile = new TableRemoval.Interaction(TableRemoval.Kind.Targeted, TableRemoval.Victims.Creature, Exile: true);
                Assert.True(exile.Matches(active, entered, game.Seats[1]));
            }
            else if (game.Turn == 2)
            {
                GoldfishPlayer.Permanent entered = Assert.Single(player.Board, permanent => permanent.Card == human);
                TableGame.Seat defender = game.Seats[0];
                var removal = new TableRemoval.Interaction(TableRemoval.Kind.Targeted, TableRemoval.Victims.Creature);
                new TableRemoval.Target(defender, entered, removal, active).Resolve();
                Assert.True(entered.Removed);
            }
        });
    }

    /// <summary>A missed look bottoms all six and cannot select a Human outside the window.</summary>
    [Fact]
    public void Attack_WinotaMissesWhenOnlyTheSeventhCardIsHuman()
    {
        GoldfishCard seventh = Human("Seventh Card");
        TableGame game = Setup([Blank, Blank, Blank, Blank, Blank, Blank, seventh]);
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            GoldfishPlayer player = active.Player;
            player.Resolve(0, entersTapped: true);
            AddReady(player, Body("Bird", 1, 1), -10);
            int library = player.Library.Length;

            GoldfishCombat.Attack(player);

            Assert.Equal(library, player.Library.Length);
            Assert.DoesNotContain(player.Board, permanent => permanent.Card == seventh);
            Assert.Equal(seventh.Name, player.Card(player.TopCard).Name);
        });
    }

    /// <summary>Solo combat keeps the original defender for each look when declarations target different rivals.</summary>
    [Fact]
    public void Attack_WinotaKeepsEachDeclaredDefenderInSoloCombat()
    {
        GoldfishCard first = Human("First Human");
        GoldfishCard second = Human("Second Human");
        GoldfishDeck deck = Deck([Winota],
            [.. Enumerable.Repeat(Blank, 7), first, Blank, Blank, Blank, Blank, Blank, second]);
        var game = new GoldfishGame(deck, PodProfile.ForBracket(3), 1, 0, new GoldfishStatistics(), new GoldfishScript
        {
            KeepDeckOrder = true,
            KeepOpeningHand = true,
            CombatRoll = () => 1,
        });
        GoldfishPlayer player = game.Player!;
        player.Open();
        player.Resolve(0, entersTapped: true);
        AddReady(player, Body("Bird One", 1, 1), -10);
        AddReady(player, Body("Bird Two", 1, 1), -11);
        game.Rivals[0].Life = 1;
        game.Rivals[1].Life = 20;
        game.Rivals[2].Life = 30;

        GoldfishCombat.Attack(player);

        Assert.False(game.Rivals[0].Alive);
        Assert.Equal(16, game.Rivals[1].Life);
        Assert.Equal(30, game.Rivals[2].Life);
        Assert.Contains(player.Board, permanent => permanent.Card == first && permanent.Tapped);
        Assert.Contains(player.Board, permanent => permanent.Card == second && permanent.Tapped);
    }

    /// <summary>Creates a deterministic Winota table with the requested cards following the opening hand.</summary>
    private static TableGame Setup(GoldfishCard[] libraryAfterOpening)
    {
        GoldfishDeck[] decks = TableTestDecks.Create();
        decks[0] = Deck([Winota], [.. Enumerable.Repeat(Blank, 7), .. libraryAfterOpening]);
        return new TableGame(decks, 7, 0, [0, 1, 2, 3], new GoldfishScript
        {
            KeepDeckOrder = true,
            KeepOpeningHand = true,
        });
    }

    /// <summary>Creates a Human entrant with an attack trigger to detect accidental attacker declaration.</summary>
    private static GoldfishCard Human(string name) => Body(name, 3, 2) with
    {
        CreatureSubtypes = ["Human"],
        Effects = [new Effect(EffectKind.Draw, Trigger.SelfAttack, 1)],
    };

    /// <summary>Builds a creature with explicit creature types and combat stats for the Winota tests.</summary>
    private static GoldfishCard Body(string name, int power, int toughness) => Spell(name, 0) with
    {
        IsPermanent = true,
        IsCreature = true,
        Types = CardType.Creature,
        Power = power,
        Toughness = toughness,
        CreatureSubtypes = ["Bird"],
    };

    /// <summary>Places a creature that can be declared as an attacker in the current combat.</summary>
    private static void AddReady(GoldfishPlayer player, GoldfishCard card, int id) =>
        player.Board.Add(new GoldfishPlayer.Permanent(card, id, -1, false, false, card.Power, ownerTurns: -1));
}
