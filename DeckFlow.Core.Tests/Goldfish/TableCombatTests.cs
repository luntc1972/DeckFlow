using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Scripted choices and outcomes of table combat.</summary>
public sealed class TableCombatTests
{
    /// <summary>A kill through blocks outranks threat, with life and then turn order breaking ties.</summary>
    [Theory]
    [InlineData(10, 8, 3)]
    [InlineData(8, 8, 0)]
    public void LethalDefenderUsesLifeThenTurnOrder(int nextLife, int laterLife, int target)
    {
        TableGame game = Scripted();
        game.Seats[0].Life = nextLife;
        game.Seats[3].Life = laterLife;
        Add(game, 1, 30, 30);
        Add(game, 0, 1, 30);
        Add(game, 3, 1, 30);
        Add(game, 2, 10, 1, evasive: true);

        AttackFirstTurn(game);

        Assert.Equal(new TableLoss(TableLossCause.Combat, 2, 1), game.Seats[target].Loss);
        Assert.Null(game.Seats[target == 0 ? 3 : 0].Loss);
        Assert.Equal(40d, game.Seats[1].Life);
    }

    /// <summary>A defender who can chump block to survive loses priority to the highest threat.</summary>
    [Theory]
    [InlineData(12, 15, 3)]
    [InlineData(15, 15, 0)]
    public void NonlethalDefenderUsesThreatThenTurnOrder(int nextPower, int laterPower, int target)
    {
        TableGame game = Scripted();
        game.Seats[1].Life = 3;
        Add(game, 1, 1, 1);
        Add(game, 0, nextPower, 30).Tapped = true;
        Add(game, 3, laterPower, 30).Tapped = true;
        Add(game, 2, 4, 4);
        game.Run(default, seat =>
        {
            if (game.Turn == 1)
            {
                GoldfishCombat.Attack(seat.Player);
                Assert.Equal(36d, game.Seats[target].Life);
            }
        });

        Assert.Equal(3d, game.Seats[1].Life);
        Assert.Equal(40d, game.Seats[target == 0 ? 3 : 0].Life);
    }

    /// <summary>Evasion and mutual lethality permit attacks while a clean loss keeps a creature back.</summary>
    [Fact]
    public void AttackersUseSafetyEvasionAndVigilance()
    {
        TableGame game = Scripted();
        Permanent weak = Add(game, 2, 1, 1);
        Permanent trade = Add(game, 2, 4, 2);
        Permanent flying = Add(game, 2, 1, 1, evasive: true, vigilance: true);
        Permanent blocker = Add(game, 0, 2, 4);

        game.Run(default, seat =>
        {
            if (game.Turn == 1)
            {
                GoldfishCombat.Attack(seat.Player);
                Assert.False(weak.Tapped);
                Assert.True(trade.Tapped);
                Assert.False(flying.Tapped);
            }
        });

        Assert.Equal(35d, game.Seats[0].Life);
        Assert.False(blocker.Removed);
    }

    /// <summary>A lethal attack commits otherwise unsafe attackers and allocates safe blocks first.</summary>
    [Fact]
    public void LethalAttackCommitsUnsafeCreaturesAndSafeBlockTakesLargest()
    {
        TableGame game = Scripted();
        game.Seats[0].Life = 8;
        Permanent first = Add(game, 2, 5, 1);
        Permanent second = Add(game, 2, 5, 1);
        Permanent third = Add(game, 2, 3, 1);
        Permanent blocker = Add(game, 0, 1, 6);

        game.Run(default, seat =>
        {
            if (game.Turn == 1)
            {
                GoldfishCombat.Attack(seat.Player);
                Assert.True(first.Removed);
                Assert.False(second.Removed);
                Assert.False(third.Removed);
                Assert.False(blocker.Removed);
                Assert.True(second.Tapped);
                Assert.Equal(0d, game.Seats[0].Life);
            }
        });
    }

    /// <summary>Chump blocks take the smallest blocker and largest attacker, then stop once the seat survives.</summary>
    [Theory]
    [InlineData(3, 2, false)]
    [InlineData(2, 2, true)]
    public void ChumpBlockUsesPowerAndBoardOrderWithSimultaneousDeaths(int firstPower, int secondPower, bool firstDies)
    {
        TableGame game = Scripted();
        game.Seats[0].Life = 10;
        Permanent firstBlocker = Add(game, 0, firstPower, 3);
        Permanent secondBlocker = Add(game, 0, secondPower, 3);
        Permanent firstAttacker = Add(game, 2, 6, 2);
        Permanent secondAttacker = Add(game, 2, 6, 2);

        AttackFirstTurn(game);

        Assert.Equal(4d, game.Seats[0].Life);
        Assert.True(firstAttacker.Removed);
        Assert.False(secondAttacker.Removed);
        Assert.Equal(firstDies, firstBlocker.Removed);
        Assert.Equal(!firstDies, secondBlocker.Removed);
    }

    /// <summary>Commander damage passes the limit only when a single commander deals enough damage.</summary>
    [Theory]
    [InlineData(21, 0, true)]
    [InlineData(20, 20, false)]
    public void CommanderDamageKeepsCommandersSeparate(int firstPower, int secondPower, bool lethal)
    {
        GoldfishDeck[] decks = Create();
        decks[2] = new GoldfishDeck([Blank, Blank], decks[2].Library, []);
        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1], new GoldfishScript { KeepOpeningHand = true });
        Add(game, 2, firstPower, 1, evasive: true, id: 0);
        if (secondPower > 0)
        {
            Add(game, 2, secondPower, 1, evasive: true, id: 1);
        }
        game.Seats[0].Life = 100;
        game.Seats[3].Life = 150;
        game.Seats[1].Life = 150;

        AttackFirstTurn(game);

        Assert.Equal(100d - firstPower - secondPower, game.Seats[0].Life);
        Assert.Equal(lethal ? new TableLoss(TableLossCause.CommanderDamage, 2, 1) : null, game.Seats[0].Loss);
        Assert.Equal(firstPower, game.Seats[0].CommanderDamage![(2, 0)]);
        if (secondPower > 0)
        {
            Assert.Equal(secondPower, game.Seats[0].CommanderDamage![(2, 1)]);
        }
    }

    /// <summary>Infect changes poison instead of life and takes priority only after life and commander damage.</summary>
    [Fact]
    public void InfectEliminatesByPoisonWithoutReducingLife()
    {
        TableGame game = Scripted();
        Permanent creature = Add(game, 2, 10, 1, evasive: true, effects: [new Effect(EffectKind.Infect, Trigger.Continuous, 1)]);
        Assert.False(creature.Tapped);

        AttackFirstTurn(game);

        Assert.Equal(10, game.Seats[0].Poison);
        Assert.Equal(40d, game.Seats[0].Life);
        Assert.Equal(new TableLoss(TableLossCause.Poison, 2, 1), game.Seats[0].Loss);
    }

    /// <summary>A blocked table stops at the round cap without a winner.</summary>
    [Fact]
    public void StalledBoardReachesRoundTwenty()
    {
        TableGame game = Scripted();
        foreach (TableGame.Seat seat in game.Seats)
        {
            Add(game, seat.Position, 0, 5);
        }

        game.Run(default, seat => GoldfishCombat.Attack(seat.Player));

        Assert.Equal(20, game.Round);
        Assert.Equal(80, game.Turn);
        Assert.Null(game.Winner);
        Assert.All(game.Seats, seat => Assert.Equal(40d, seat.Life));
    }

    /// <summary>Runs the initial scripted combat and exposes each seat for fixture assertions.</summary>
    private static void AttackFirstTurn(TableGame game) => game.Run(default, seat =>
    {
        if (game.Turn == 1)
        {
            GoldfishCombat.Attack(seat.Player);
        }
    });

    [Theory]
    [InlineData("Defender (This creature can't attack.)\nFlying", false, true)]
    [InlineData("Flying, defender", false, true)]
    [InlineData("This creature can't block.", true, true)]
    [InlineData("This creature can't block alone.", true, false)]
    [InlineData("Defender until end of turn", true, false)]
    public void Attack_RestrictionsApplyToDeclarationAndLethalForecast(string text, bool attacks, bool covered)
    {
        TableGame game = Scripted();
        game.Seats[0].Life = 3;
        var body = AddProfiledCreature(game, 2, text, "4", "2");
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            Assert.True(seat.Player.Ready(body));
            Assert.Equal(attacks, TableCombat.CanAttackForLethal(seat));
            GoldfishCombat.Attack(seat.Player);
            Assert.Equal(attacks, body.Tapped);
            Assert.Equal(attacks, game.Seats[0].Loss is not null);
            Assert.Equal(covered, body.Card.Lines.All(line => !line.NeedsReading));
        });
    }

    /// <summary>Checks that the table assigns only blockers that can legally block a flying attacker.</summary>
    [Theory]
    [InlineData("Flying", "", false)]
    [InlineData("Flying", "Flying", true)]
    [InlineData("Flying", "Reach", true)]
    [InlineData("Flying", "Defender\nFlying", true)]
    [InlineData("Flying", "Flying\nThis creature can't block.", false)]
    [InlineData("Flying", "Flying\nThis creature can't block alone.", true)]
    [InlineData("Flying\nThis creature can't be blocked.", "Flying", false)]
    public void Combat_FlyingAttacker_OnlyAssignsLegalBlockers(string attackerAbility, string blockerAbility, bool blocks)
    {
        TableGame game = Scripted();
        game.Seats[0].Life = 3;
        Permanent attacker = AddProfiledCreature(game, 2, attackerAbility, "4", "2");
        Permanent blocker = AddProfiledCreature(game, 0, blockerAbility, "6", "2");

        game.Run(default, seat =>
        {
            if (game.Turn == 1)
            {
                GoldfishCombat.Attack(seat.Player);

                Assert.Equal(blocks, blocker.Removed);
                Assert.Equal(blocks, attacker.Removed);
                Assert.Equal(blocks, game.Seats[0].Loss is null);
            }
        });
    }

    /// <summary>Profiles the given creature and inserts it into the scripted combat board.</summary>
    private static Permanent AddProfiledCreature(TableGame game, int seat, string oracle, string power, string toughness)
    {
        var data = GoldfishCardProfilerTests.Card("Test creature", "Creature", oracle) with
        {
            Power = power,
            Toughness = toughness,
        };
        GoldfishCard card = GoldfishCardProfilerTests.Profile(data).Library.Single(card => card.Name == "Test creature");
        var permanent = new Permanent(card, -1, -1, false, false, card.Power);
        game.Seats[seat].Player.Board.Add(permanent);
        return permanent;
    }

    /// <summary>Places a fixture creature on the selected battlefield with its starting combat stats.</summary>
    private static Permanent Add(TableGame game, int seat, int power, int toughness, bool evasive = false, bool vigilance = false, int id = -1,
        IReadOnlyList<Effect>? effects = null)
    {
        var card = new GoldfishCard
        {
            IsCreature = true,
            IsPermanent = true,
            IsEvasive = evasive,
            HasVigilance = vigilance,
            Effects = effects ?? [],
            Toughness = toughness,
            Power = power,
            Name = "Scripted creature",
        };
        var permanent = new Permanent(card, id, -1, false, false, power);
        game.Seats[seat].Player.Board.Add(permanent);
        return permanent;
    }
}
